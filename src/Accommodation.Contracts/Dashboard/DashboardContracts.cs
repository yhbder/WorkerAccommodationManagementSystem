namespace Accommodation.Contracts.Dashboard;

/// <summary>
/// The proposal's 12 dashboard indicators plus the capacity figures.
/// Operational capacity = total beds - (under maintenance + out of service).
/// Contractual gap = contracted beds - occupied beds (per employer; aggregated here).
/// OccupancyRate values are percentages in the range 0-100 (74.3 = 74.3 %), not fractions.
/// </summary>
public sealed record DashboardSummaryDto(
    int TotalBuildings,
    int TotalRooms,
    int TotalBeds,
    int OccupiedBeds,
    int AvailableBeds,
    int ContractedBeds,
    int BedsUnderMaintenance,
    decimal OccupancyRate,
    int ContractsNearingExpiry,
    int WorkersExpectedToCheckOut,
    int OpenMaintenanceRequests,
    int OverdueMaintenanceRequests,
    int OperationalCapacity,
    int ContractualGap,
    IReadOnlyList<BuildingOccupancyDto> Buildings,
    /// <summary>The window behind ContractsNearingExpiry: Settings › Contract expiry warning (days).</summary>
    int ContractExpiryWarningDays = 60);

public sealed record BuildingOccupancyDto(string Code, string Name, int TotalBeds, int OccupiedBeds, decimal OccupancyRate);
