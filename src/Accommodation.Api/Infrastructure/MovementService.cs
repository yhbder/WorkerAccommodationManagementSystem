using System.Data;
using System.Security.Claims;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Settings;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// The movement workflow: request → (approval) → execution, plus reservation expiry. Every write runs in one
/// read-committed transaction that first takes update locks, in a fixed order, on exactly the rows it must not race
/// on (movement, employer, worker, beds), so a bed is never double-booked, a worker never holds two beds (the
/// filtered unique index on Bed.WorkerId backs that at the database) and an employer's contract count is exact,
/// while readers, under read-committed snapshot, never wait. Deadlocks and number collisions are retried from scratch.
/// </summary>
public sealed class MovementService(AppDbContext db, BuildingScope scope, ContractService contracts, IHttpContextAccessor accessor,
    NotificationService notifications, AccessControlService access, TimeProvider clock, ILogger<MovementService> log)
{
    private const int MaxAttempts = 3;
    private ClaimsPrincipal User => accessor.HttpContext?.User ?? new ClaimsPrincipal();

    // ---- Public operations ----------------------------------------------------------------------

    public Task<Movement> RequestAsync(RequestMovementRequest r, CancellationToken ct) =>
        InTransactionAsync(async now =>
        {
            ValidateText(r.Reason, nameof(r.Reason));
            ValidateText(r.ExceptionReason, nameof(r.ExceptionReason));
            ValidateText(r.InspectionNotes, nameof(r.InspectionNotes));
            if (r.Type is MovementType.CheckOut or MovementType.MoveOut && r.ToBedId is not null)
                throw ApiProblemException.Validation(nameof(r.ToBedId), "A check-out or move-out has no target bed.");

            var settings = await contracts.SettingsAsync(ct);
            var (m, ctx) = await BuildAsync(r.Type, r.WorkerId, r.ToBedId, r.Reason, r.ExceptionReason, r.ReservedUntil,
                r.KeyHandedOver, r.CardHandedOver, r.InspectionPassed, r.InspectionNotes, null, settings, new Dictionary<Guid, int>(), now, ct);
            m.Number = (await NextNumberAsync(now, 1, ct))[0];
            db.Movements.Add(m);
            if (!m.RequiresApproval) await ApplyAsync(m, ctx, now, ct);
            else await notifications.MovementApprovalRequestedAsync(m, ct);
            return m;
        }, ct);

    public Task<(Guid BatchId, List<Movement> Items, bool Pending)> BulkAsync(BulkMovementRequest r, CancellationToken ct)
    {
        if (r.Type is not (MovementType.CheckIn or MovementType.Transfer))
            throw ApiProblemException.Validation(nameof(r.Type), "Bulk movements are check-ins or transfers.");
        if (r.Items is null || r.Items.Count == 0) throw ApiProblemException.Validation(nameof(r.Items), "At least one item is required.");
        if (r.Items.Count > 200) throw ApiProblemException.Validation(nameof(r.Items), "At most 200 items per batch.");
        if (r.Items.Select(i => i.WorkerId).Distinct().Count() != r.Items.Count)
            throw ApiProblemException.Validation(nameof(r.Items), "A worker appears more than once.");
        if (r.Items.Select(i => i.ToBedId).Distinct().Count() != r.Items.Count)
            throw ApiProblemException.Validation(nameof(r.Items), "A bed appears more than once.");
        ValidateText(r.Reason, nameof(r.Reason));
        ValidateText(r.ExceptionReason, nameof(r.ExceptionReason));

        return InTransactionAsync(async now =>
        {
            var settings = await contracts.SettingsAsync(ct);
            var batch = Guid.NewGuid();
            // The whole batch is locked up front in the fixed order; the per-item locks below then find their rows held.
            await LockWorkersAndBedsAsync(r.Items.Select(i => i.WorkerId).ToList(), r.Items.Select(i => i.ToBedId), ct);
            var pendingAdds = new Dictionary<Guid, int>();
            var errors = new Dictionary<string, string[]>();
            var built = new List<(Movement Movement, Context Ctx)>();
            for (var i = 0; i < r.Items.Count; i++)
            {
                var item = r.Items[i];
                try
                {
                    built.Add(await BuildAsync(r.Type, item.WorkerId, item.ToBedId, r.Reason, r.ExceptionReason, null,
                        r.KeyHandedOver, r.CardHandedOver, null, null, batch, settings, pendingAdds, now, ct));
                }
                catch (ApiProblemException ex) when (ex.Status is StatusCodes.Status400BadRequest or StatusCodes.Status404NotFound or StatusCodes.Status409Conflict)
                {
                    errors[$"Items[{i}]"] = [ex.Errors is { Count: > 0 } ? string.Join(" ", ex.Errors.Values.SelectMany(v => v)) : ex.Detail ?? ex.Title];
                }
            }
            if (errors.Count > 0)
                throw new ApiProblemException(StatusCodes.Status400BadRequest, "One or more items cannot be moved.", null, errors);

            // The batch waits or runs as a whole: one item needing approval holds all of them.
            var pending = built.Any(x => x.Movement.RequiresApproval);
            var numbers = await NextNumberAsync(now, built.Count, ct);
            for (var i = 0; i < built.Count; i++)
            {
                var m = built[i].Movement;
                m.Number = numbers[i];
                m.RequiresApproval = pending;
                db.Movements.Add(m);
            }
            if (!pending)
                foreach (var (m, ctx) in built) await ApplyAsync(m, ctx, now, ct);
            else if (built.Count > 0) await notifications.BulkApprovalRequestedAsync(batch, built.Count, r.Type, built[0].Movement, ct);
            return (batch, built.Select(x => x.Movement).ToList(), pending);
        }, ct);
    }

    public Task<Movement> ApproveAsync(Guid id, string? note, CancellationToken ct) =>
        InTransactionAsync(async now =>
        {
            ValidateText(note, "Note");
            var m = await LoadForDecisionAsync(id, ct);
            if (m.RequestedByUserId == User.UserId())
                throw ApiProblemException.Forbidden("Self-approval is not allowed", "A movement must be approved by someone other than the user who requested it.");
            var ctx = await LoadAndCheckAsync(m, ct);
            Decide(m, MovementStatus.Approved, note, now);
            await ApplyAsync(m, ctx, now, ct);
            await notifications.MovementDecidedAsync(m, ct);
            return m;
        }, ct);

    public Task<Movement> RejectAsync(Guid id, string? note, CancellationToken ct) =>
        InTransactionAsync(async now =>
        {
            ValidateText(note, "Note");
            var m = await LoadForDecisionAsync(id, ct);
            Decide(m, MovementStatus.Rejected, note, now);
            await notifications.MovementDecidedAsync(m, ct);
            return m;
        }, ct);

    /// <summary>Withdraws a pending request, or releases the bed held by an executed reservation.</summary>
    public Task<Movement> CancelAsync(Guid id, string? note, CancellationToken ct) =>
        InTransactionAsync(async now =>
        {
            ValidateText(note, "Note");
            await LockAsync("Movements", [id], ct);
            var m = await db.Movements.Include(x => x.Worker).ThenInclude(w => w.Employer)
                .Include(x => x.FromBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
                .Include(x => x.ToBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
                .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiProblemException.NotFound("Movement not found");
            EnsureInScope(m);
            if (m.ToBed is not null)
            {
                // Releasing a held bed races with a check-in into it: lock, then look at the bed as committed.
                await LockWorkersAndBedsAsync([m.WorkerId], [m.ToBed.Id], ct);
                await db.Entry(m.ToBed).ReloadAsync(ct);
            }
            if (m.Status == MovementStatus.Requested)
            {
                Decide(m, MovementStatus.Cancelled, note, now);
                return m;
            }
            if (m is { Status: MovementStatus.Executed, Type: MovementType.Reservation, ToBed: not null }
                && m.ToBed.Status == BedStatus.Reserved && m.ToBed.ReservedForWorkerId == m.WorkerId)
            {
                Release(m.ToBed, now);
                Decide(m, MovementStatus.Cancelled, note, now);
                return m;
            }
            throw ApiProblemException.Conflict("Movement cannot be cancelled",
                "Only pending requests and active reservations can be cancelled; correct an executed movement with a new one.");
        }, ct);

    /// <summary>Frees beds whose reservation ran out and marks their reservation movements Expired. Returns the count.</summary>
    public Task<int> ExpireReservationsAsync(DateTimeOffset now, CancellationToken ct) =>
        InTransactionAsync(async _ =>
        {
            var candidates = await db.Beds.AsNoTracking()
                .Where(b => b.Status == BedStatus.Reserved && b.ReservedUntil != null && b.ReservedUntil < now).Select(b => b.Id).ToListAsync(ct);
            if (candidates.Count == 0) return 0;
            // A check-in may be consuming one of these reservations right now: lock, then re-read. The reservation
            // movements are locked before the beds (the fixed order): a cancel holds its movement and then waits for
            // the bed, so taking the bed first and the movement at save deadlocked expiry against a cancel.
            var reservationIds = await db.Movements.AsNoTracking()
                .Where(m => m.Type == MovementType.Reservation && m.Status == MovementStatus.Executed && m.ToBedId != null && candidates.Contains(m.ToBedId.Value))
                .Select(m => m.Id).ToListAsync(ct);
            await LockAsync("Movements", reservationIds, ct);
            await LockAsync("Beds", candidates, ct);
            var beds = await db.Beds.Where(b => candidates.Contains(b.Id) && b.Status == BedStatus.Reserved && b.ReservedUntil != null && b.ReservedUntil < now).ToListAsync(ct);
            if (beds.Count == 0) return 0;
            var bedIds = beds.Select(b => b.Id).ToList();
            var reservations = await db.Movements.Include(m => m.Worker)
                .Where(m => m.Type == MovementType.Reservation && m.Status == MovementStatus.Executed && m.ToBedId != null && bedIds.Contains(m.ToBedId.Value))
                .ToListAsync(ct);
            foreach (var bed in beds)
            {
                foreach (var m in reservations.Where(m => m.ToBedId == bed.Id && m.WorkerId == bed.ReservedForWorkerId))
                {
                    m.Status = MovementStatus.Expired;
                    m.DecidedAt = now;
                    m.DecisionNote = "Reservation expired";
                    await notifications.ReservationExpiredAsync(m, ct);
                }
                Release(bed, now);
            }
            return beds.Count;
        }, ct);

    /// <summary>
    /// Records a movement an inventory count has proved (dry-run defect D-025): the worker found in a bed is checked
    /// into it, the worker registered in a bed found empty is checked out of it. Runs inside the caller's transaction
    /// (the report's beds are already locked), needs no approval and is executed at once, so it writes the same
    /// movement row, audit entry and access-control command as a movement raised from the Movements page. An
    /// employer without a contracted bed left is still a conflict under the Block policy; under Warn the check-in is
    /// marked over contract with the count as the exception reason.
    /// </summary>
    public async Task<Movement> RecordFromInventoryAsync(MovementType type, Guid workerId, Guid? toBedId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        if (type is not (MovementType.CheckIn or MovementType.CheckOut))
            throw new ArgumentOutOfRangeException(nameof(type), type, "An inventory count records check-ins and check-outs only.");
        var settings = await contracts.SettingsAsync(ct);
        var (m, ctx) = await BuildAsync(type, workerId, toBedId, reason, type == MovementType.CheckIn ? reason : null, null,
            false, false, null, null, null, settings, new Dictionary<Guid, int>(), now, ct);
        m.RequiresApproval = false;                       // the count is the evidence; there is nothing left to approve
        m.Number = (await NextNumberAsync(now, 1, ct))[0];
        db.Movements.Add(m);
        await ApplyAsync(m, ctx, now, ct);
        return m;
    }

    // ---- Building a movement ---------------------------------------------------------------------

    private sealed record Context(Worker Worker, Bed? Current, Bed? Target);

    private async Task<(Movement, Context)> BuildAsync(MovementType type, Guid workerId, Guid? toBedId, string? reason, string? exceptionReason,
        DateTimeOffset? reservedUntil, bool key, bool card, bool? inspectionPassed, string? inspectionNotes, Guid? batchId,
        SystemSettings settings, Dictionary<Guid, int> pendingAdds, DateTimeOffset now, CancellationToken ct)
    {
        if (type is MovementType.Reservation or MovementType.CheckIn or MovementType.Transfer && toBedId is null)
            throw ApiProblemException.Validation("ToBedId", "A target bed is required.");

        var m = new Movement
        {
            Id = Guid.NewGuid(),
            Type = type,
            Status = MovementStatus.Requested,
            WorkerId = workerId,
            ToBedId = type is MovementType.CheckOut or MovementType.MoveOut ? null : toBedId,
            Reason = Clean(reason),
            ExceptionReason = Clean(exceptionReason),
            KeyHandedOver = key,
            CardHandedOver = card,
            InspectionPassed = type is MovementType.CheckOut or MovementType.MoveOut ? inspectionPassed : null,
            InspectionNotes = type is MovementType.CheckOut or MovementType.MoveOut ? Clean(inspectionNotes) : null,
            BatchId = batchId,
            RequestedByUserId = User.UserId(),
            RequestedByName = User.DisplayName(),
            RequestedAt = now
        };
        var ctx = await LoadAndCheckAsync(m, ct);
        m.Worker = ctx.Worker;
        m.FromBedId = ctx.Current?.Id;
        m.FromLocation = ctx.Current is null ? null : Location(ctx.Current);
        m.ToLocation = ctx.Target is null ? null : Location(ctx.Target);

        if (type == MovementType.Reservation)
        {
            if (reservedUntil is { } until && until <= now)
                throw ApiProblemException.Validation("ReservedUntil", "The reservation must end in the future.");
            m.ReservedUntil = reservedUntil ?? now.AddHours(Math.Max(1, settings.ReservationExpiryHours));
        }

        // Contract check: reservations and check-ins add to the employer's use of beds, unless the worker is
        // checking into the bed already reserved for them (the reservation is simply consumed).
        var addsOccupancy = type is MovementType.Reservation || (type is MovementType.CheckIn && ctx.Target!.ReservedForWorkerId != ctx.Worker.Id);
        if (addsOccupancy)
        {
            var employerId = ctx.Worker.EmployerId;
            var cap = await contracts.CapacityAsync(employerId, DateOnly.FromDateTime(now.UtcDateTime), ct);
            // A bed in a room contracted to the employer is its own and never over contract; only a bed outside those
            // rooms draws on the employer's bed and room-count contracts.
            if (!cap.IsOwnRoom(ctx.Target!.RoomId))
            {
                var already = pendingAdds.GetValueOrDefault(employerId);
                if (cap.FreeOutsideRooms - already <= 0)
                {
                    var detail = cap.RoomIds.Count == 0
                        ? $"{ctx.Worker.Employer.Name} has {cap.Contracted} contracted bed(s) in force, {cap.Occupied} occupied and {cap.Reserved} reserved."
                        : $"Bed {Location(ctx.Target)} is outside the {cap.RoomIds.Count} room(s) contracted to {ctx.Worker.Employer.Name}, whose other contracts leave no bed: {cap.Contracted - cap.RoomBeds} contracted bed(s) outside those rooms, {cap.UsedOutsideRooms} in use.";
                    if (settings.OverContractPolicy == OverContractPolicy.Block)
                        throw ApiProblemException.Conflict("Employer has no contracted bed left", detail);
                    if (m.ExceptionReason is null)
                        throw ApiProblemException.Validation("ExceptionReason", $"The employer has no contracted bed left ({detail}) Give a reason for the exception; it will need approval.");
                    m.OverContract = true;
                }
                pendingAdds[employerId] = already + 1;
            }
        }
        m.RequiresApproval = m.OverContract || settings.RequiresApproval(type);
        return (m, ctx);
    }

    /// <summary>
    /// Loads the worker and the beds involved (tracked, inside the caller's transaction) and checks the movement's
    /// preconditions against the current state. Used when a movement is requested and again when it is approved.
    /// </summary>
    private async Task<Context> LoadAndCheckAsync(Movement m, CancellationToken ct)
    {
        await LockWorkersAndBedsAsync([m.WorkerId], m.ToBedId is { } toBed ? [toBed] : [], ct);
        // An approval loads the movement with its worker and beds before these locks; a movement that committed
        // while we waited has changed them since, and the queries below would hand back those tracked (stale)
        // instances unchanged. Re-read them now that the locks are held.
        var stale = db.ChangeTracker.Entries().Where(e => e.State == EntityState.Unchanged && e.Entity switch
        {
            Worker w => w.Id == m.WorkerId,
            Bed b => b.Id == m.ToBedId || b.Id == m.FromBedId || b.WorkerId == m.WorkerId || b.ReservedForWorkerId == m.WorkerId,
            _ => false
        }).ToList();
        foreach (var entry in stale) await entry.ReloadAsync(ct);
        var worker =await db.Workers.Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == m.WorkerId, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        var current = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == worker.Id, ct);
        Bed? target = null;
        if (m.ToBedId is { } toBedId)
            target = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).Include(b => b.Worker).Include(b => b.ReservedForWorker)
                         .FirstOrDefaultAsync(b => b.Id == toBedId, ct)
                     ?? throw ApiProblemException.Validation("ToBedId", "Bed not found.");

        if (current is not null && !scope.Allows(current.Room.Building.Code))
            throw ApiProblemException.Forbidden("Building outside your scope", $"The worker's current bed is in {current.Room.Building.Code}.");
        if (target is not null && !scope.Allows(target.Room.Building.Code))
            throw ApiProblemException.Forbidden("Building outside your scope", $"Bed {Location(target)} is in {target.Room.Building.Code}.");
        if (m.FromBedId is not null && current?.Id != m.FromBedId)
            throw ApiProblemException.Conflict("Worker's bed changed since the request",
                $"{worker.FullName} no longer occupies {m.FromLocation}; reject this request and raise a new one.");

        switch (m.Type)
        {
            case MovementType.Reservation:
                if (!worker.IsActive) throw ApiProblemException.Conflict("Worker is inactive");
                if (current is not null) throw ApiProblemException.Conflict("Worker already has a bed", $"{worker.FullName} occupies {Location(current)}.");
                var held = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building)
                    .FirstOrDefaultAsync(b => b.ReservedForWorkerId == worker.Id && b.Status == BedStatus.Reserved && b.Id != target!.Id, ct);
                if (held is not null)
                    throw ApiProblemException.Conflict("Worker already holds a reservation", $"Bed {Location(held)} is reserved for {worker.FullName}; cancel that reservation first.");
                EnsureFree(target!, worker);
                break;
            case MovementType.CheckIn:
                if (current is not null) throw ApiProblemException.Conflict("Worker already has a bed", $"{worker.FullName} occupies {Location(current)}; use a transfer.");
                EnsureFree(target!, worker);
                break;
            case MovementType.Transfer:
                if (current is null) throw ApiProblemException.Conflict("Worker has no bed", "Check the worker in first.");
                if (target!.Id == current.Id) throw ApiProblemException.Validation("ToBedId", "The worker already occupies this bed.");
                EnsureFree(target, worker);
                break;
            case MovementType.CheckOut:
                if (current is null) throw ApiProblemException.Conflict("Worker has no bed", $"{worker.FullName} is not checked in.");
                break;
            case MovementType.MoveOut:
                if (!worker.IsActive && current is null) throw ApiProblemException.Conflict("Worker already moved out");
                break;
        }
        // A room contracted to another employer by specific rooms is that employer's alone while the contract runs.
        if (target is not null && m.Type is MovementType.Reservation or MovementType.CheckIn or MovementType.Transfer)
        {
            var holder = await contracts.RoomHolderAsync(target.RoomId, worker.EmployerId, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct);
            if (holder is not null)
                throw ApiProblemException.Conflict("Room is contracted to another employer",
                    $"Room {target.Room.Building.Code}/{target.Room.Number} is contracted to {holder.Employer.Name} ({holder.Number}, until {holder.EndDate:yyyy-MM-dd}); {worker.FullName} works for {worker.Employer.Name}.");
        }
        return new Context(worker, current, target);
    }

    private static void EnsureFree(Bed bed, Worker worker)
    {
        if (bed.WorkerId is not null || bed.Status == BedStatus.Occupied)
            throw ApiProblemException.Conflict("Bed is occupied", $"Bed {Location(bed)} is occupied by {bed.Worker?.FullName ?? "another worker"}.");
        if (bed.Status is BedStatus.UnderMaintenance or BedStatus.OutOfService)
            throw ApiProblemException.Conflict("Bed is not available", $"Bed {Location(bed)} is {bed.Status}.");
        if (bed.Status == BedStatus.Reserved && bed.ReservedForWorkerId is not null && bed.ReservedForWorkerId != worker.Id)
            throw ApiProblemException.Conflict("Bed is reserved for another worker", $"Bed {Location(bed)} is held for {bed.ReservedForWorker?.FullName ?? "another worker"}.");
    }

    // ---- Executing a movement --------------------------------------------------------------------

    private async Task ApplyAsync(Movement m, Context ctx, DateTimeOffset now, CancellationToken ct)
    {
        var (worker, current, target) = ctx;
        switch (m.Type)
        {
            case MovementType.Reservation:
                target!.Status = BedStatus.Reserved;
                target.ReservedForWorkerId = worker.Id;
                target.ReservedUntil = m.ReservedUntil;
                target.StatusChangedAt = now;
                break;
            case MovementType.CheckIn:
                await ReleaseOtherReservationsAsync(worker, target!.Id, m, now, ct);
                Occupy(target, worker, now);
                worker.CheckedInAt = now;
                worker.IsActive = true;
                break;
            case MovementType.Transfer:
                Release(current!, now);
                Occupy(target!, worker, now);
                break;
            case MovementType.CheckOut:
                Release(current!, now);
                worker.CheckedInAt = null;
                break;
            case MovementType.MoveOut:
                if (current is not null) Release(current, now);
                await ReleaseOtherReservationsAsync(worker, null, m, now, ct);
                worker.CheckedInAt = null;
                worker.IsActive = false;
                break;
        }
        // Doors follow beds: grant at the new building, revoke at the old one (queued in this transaction).
        await access.OnMovementExecutedAsync(m, worker, current, target, ct);
        m.Status = MovementStatus.Executed;
        m.ExecutedAt = now;
        m.ExecutedByUserId = User.UserId() is var id && id != Guid.Empty ? id : null;
        m.ExecutedByName = User.Identity?.IsAuthenticated == true ? User.DisplayName() : "system";
    }

    /// <summary>A worker checking in or moving out gives up any bed still held for them elsewhere.</summary>
    private async Task ReleaseOtherReservationsAsync(Worker worker, Guid? exceptBedId, Movement by, DateTimeOffset now, CancellationToken ct)
    {
        var held = await db.Beds.Where(b => b.ReservedForWorkerId == worker.Id && b.Status == BedStatus.Reserved && b.Id != exceptBedId).ToListAsync(ct);
        if (held.Count == 0) return;
        var ids = held.Select(b => b.Id).ToList();
        var reservations = await db.Movements
            .Where(r => r.WorkerId == worker.Id && r.Type == MovementType.Reservation && r.Status == MovementStatus.Executed && r.ToBedId != null && ids.Contains(r.ToBedId.Value))
            .ToListAsync(ct);
        foreach (var r in reservations)
        {
            r.Status = MovementStatus.Cancelled;
            r.DecidedAt = now;
            r.DecisionNote = $"Superseded by {by.Number}";
        }
        foreach (var bed in held) Release(bed, now);
    }

    private static void Occupy(Bed bed, Worker worker, DateTimeOffset now)
    {
        bed.Status = BedStatus.Occupied;
        bed.WorkerId = worker.Id;
        bed.ReservedForWorkerId = null;
        bed.ReservedUntil = null;
        bed.StatusChangedAt = now;
    }

    /// <summary>Frees the bed. A bed under maintenance or out of service keeps that state and only loses its occupant.</summary>
    private static void Release(Bed bed, DateTimeOffset now)
    {
        if (bed.Status is BedStatus.Occupied or BedStatus.Reserved) bed.Status = BedStatus.Available;
        bed.WorkerId = null;
        bed.ReservedForWorkerId = null;
        bed.ReservedUntil = null;
        bed.StatusChangedAt = now;
    }

    // ---- Decisions -------------------------------------------------------------------------------

    private async Task<Movement> LoadForDecisionAsync(Guid id, CancellationToken ct)
    {
        await LockAsync("Movements", [id], ct);   // two approvers, or an approver and a cancel, take turns
        var m = await db.Movements.Include(x => x.Worker).ThenInclude(w => w.Employer)
            .Include(x => x.FromBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .Include(x => x.ToBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiProblemException.NotFound("Movement not found");
        EnsureInScope(m);
        if (m.Status != MovementStatus.Requested)
            throw ApiProblemException.Conflict("Movement is not awaiting approval", $"{m.Number} is {m.Status}.");
        return m;
    }

    private void EnsureInScope(Movement m)
    {
        if (m.FromBed is not null && !scope.Allows(m.FromBed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        if (m.ToBed is not null && !scope.Allows(m.ToBed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
    }

    private void Decide(Movement m, MovementStatus status, string? note, DateTimeOffset now)
    {
        m.Status = status;
        m.DecidedByUserId = User.UserId();
        m.DecidedByName = User.DisplayName();
        m.DecidedAt = now;
        m.DecisionNote = Clean(note);
    }

    // ---- Plumbing --------------------------------------------------------------------------------

    /// <summary>
    /// Runs the work in a read-committed transaction and saves. The context uses SQL Server's retrying execution
    /// strategy, so the transaction has to run inside it; on top of that, a deadlock (two bulk batches locking in
    /// different orders) or a number collision rolls back, clears the tracker and retries from scratch, so the
    /// loser re-reads the bed and gets the business conflict instead of a database error. Serializable isolation
    /// was used before: its range locks deadlocked concurrent check-ins on the number index and, leaking onto
    /// pooled connections, stalled every reader for the deadlock-detection interval (seen in the load test).
    /// </summary>
    private Task<T> InTransactionAsync<T>(Func<DateTimeOffset, Task<T>> work, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            for (var attempt = 1; ; attempt++)
            {
                db.ChangeTracker.Clear();
                var now = clock.GetUtcNow();
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                try
                {
                    var result = await work(now);
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    return result;
                }
                catch (Exception ex) when (attempt < MaxAttempts && IsTransient(ex))
                {
                    log.LogWarning(ex, "Movement transaction attempt {Attempt} failed; retrying", attempt);
                    try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already rolled back by the server */ }
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), ct);
                }
            }
        });

    private static bool IsTransient(Exception ex)
    {
        var sql = ex as SqlException ?? ex.InnerException as SqlException;
        return sql is not null && sql.Errors.Cast<SqlError>().Any(e => e.Number is 1205 or 2601 or 2627);
    }

    /// <summary>MV-yyyy-nnnn from the year's counter row (<see cref="NumberSequences"/>), taken inside the transaction after the row locks.</summary>
    private async Task<string[]> NextNumberAsync(DateTimeOffset now, int count, CancellationToken ct)
    {
        var prefix = $"MV-{now.Year}-";
        var first = await NumberSequences.NextAsync(db, prefix, count,
            async c => NumberSequences.Tail(await db.Movements.Where(m => m.Number.StartsWith(prefix)).MaxAsync(m => (string?)m.Number, c), prefix), ct);
        return NumberSequences.Format(prefix, first, count);
    }

    // ---- Row locks -------------------------------------------------------------------------------
    // Readers run under read-committed snapshot and never wait on these; what a movement must not race on is
    // locked with an update lock held to the end of the transaction, always in the same order (movement,
    // employer, worker, beds) so two movements cannot deadlock on each other. A second movement for the same
    // worker, bed or employer waits for the first to commit and then reads the committed state.

    private Task LockAsync(string table, IEnumerable<Guid> ids, CancellationToken ct) => RowLocks.LockAsync(db, table, ids, ct);

    /// <summary>Locks the workers' employers, the workers, their current beds and the target beds, in that order.</summary>
    private async Task LockWorkersAndBedsAsync(IReadOnlyList<Guid> workerIds, IEnumerable<Guid> targetBedIds, CancellationToken ct)
    {
        var employerIds = await db.Workers.AsNoTracking().Where(w => workerIds.Contains(w.Id)).Select(w => w.EmployerId).ToListAsync(ct);
        await LockAsync("Employers", employerIds, ct);
        await LockAsync("Workers", workerIds, ct);
        var currentBeds = await db.Beds.AsNoTracking().Where(b => b.WorkerId != null && workerIds.Contains(b.WorkerId.Value)).Select(b => b.Id).ToListAsync(ct);
        await LockAsync("Beds", currentBeds.Concat(targetBedIds), ct);
    }

    public static string Location(Bed bed) => $"{bed.Room.Building.Code} / {bed.Room.Number} / {bed.Code}";

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void ValidateText(string? text, string field)
    {
        if (text is { Length: > 2000 }) throw ApiProblemException.Validation(field, $"{field} must be at most 2000 characters.");
    }
}

/// <summary>Every 10 minutes: expire lapsed reservations; once a day refresh the employers' cached contract summaries.</summary>
public sealed class MovementScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<MovementScheduler> log) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(10);
    private DateOnly _summariesRefreshedOn;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Movement scheduling pass failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var now = clock.GetUtcNow();
        var expired = await scope.ServiceProvider.GetRequiredService<MovementService>().ExpireReservationsAsync(now, ct);
        if (expired > 0) log.LogInformation("Expired {Count} reservation(s)", expired);

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today != _summariesRefreshedOn)
        {
            var changed = await scope.ServiceProvider.GetRequiredService<ContractService>().RefreshAllSummariesAsync(today, ct);
            _summariesRefreshedOn = today;
            if (changed > 0) log.LogInformation("Refreshed the contract summary of {Count} employer(s)", changed);
        }
    }
}
