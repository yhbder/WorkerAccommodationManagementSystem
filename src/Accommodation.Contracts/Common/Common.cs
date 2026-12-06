namespace Accommodation.Contracts.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Skip, int Take);

public sealed record AttachmentDto(Guid Id, string Url, string ContentType, long SizeBytes, DateTimeOffset UploadedAt);

/// <summary>Photo bytes travel as base64 in a JSON body; the API stores them and returns a public URL.</summary>
public sealed record UploadPhotoRequest(string EntityType, Guid? EntityId, string Base64Content, string ContentType, string? FileName);

public sealed record LookupDto(Guid Id, string Code, string Name);
