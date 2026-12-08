namespace Accommodation.Api.Data.Entities;

/// <summary>
/// One counter row per number prefix ("MV-2026-", "MR-2026-"): the next value to hand out. Allocated with a
/// single-row update by <see cref="Infrastructure.NumberSequences"/>, so concurrent requests never read the same
/// highest number.
/// </summary>
public sealed class NumberSequence
{
    public string Prefix { get; set; } = "";
    public int Next { get; set; }
}
