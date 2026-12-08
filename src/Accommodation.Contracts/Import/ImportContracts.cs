namespace Accommodation.Contracts.Import;

/// <summary>
/// The migration datasets, each with an Excel template and an import endpoint. The order is the order a
/// cutover loads them in: structure first, then employers and contracts, then workers (who need both), then
/// assets and the open maintenance backlog.
/// </summary>
public enum ImportDataset
{
    Structure,
    Employers,
    Workers,
    Assets,
    Maintenance
}

public enum ImportRowStatus
{
    /// <summary>A new record will be (or was) created.</summary>
    Created,
    /// <summary>An existing record, found by its code, will be (or was) updated with the row's values.</summary>
    Updated,
    /// <summary>The row matched an existing worker by employee number and was linked to it instead of duplicated.</summary>
    Linked,
    /// <summary>Nothing to do: the row duplicates a record that already exists unchanged.</summary>
    Skipped,
    /// <summary>The row is invalid and blocks the import.</summary>
    Error
}

/// <summary>What an endpoint offers for a dataset; the client lists only the datasets the caller may import.</summary>
public sealed record ImportDatasetDto(
    ImportDataset Dataset,
    string Title,
    string Description,
    string Permission,
    IReadOnlyList<string> Sheets);

/// <summary>The uploaded workbook (base64, like photos) and whether to only check it.</summary>
public sealed record ImportRequest(string FileName, string Base64Content, bool DryRun = true);

public sealed record ImportRowResult(string Sheet, int Row, string Key, ImportRowStatus Status, string? Message);

/// <summary>
/// Reconciliation line for the trial migration: what the file holds for one building (or employer) against what
/// the database already has, so the counts can be agreed before cutover.
/// </summary>
public sealed record ImportGroupCount(
    string Group,
    string? Name,
    int InFile,
    int Created,
    int Updated,
    int Linked,
    int Skipped,
    int Errors,
    int ExistingBefore,
    int ExpectedAfter);

public sealed record ImportResult(
    ImportDataset Dataset,
    bool DryRun,
    bool Committed,
    string GroupLabel,
    string UnitLabel,
    int TotalRows,
    int Created,
    int Updated,
    int Linked,
    int Skipped,
    int Errors,
    IReadOnlyList<ImportRowResult> Rows,
    IReadOnlyList<ImportGroupCount> Groups)
{
    public bool Clean => Errors == 0;
}
