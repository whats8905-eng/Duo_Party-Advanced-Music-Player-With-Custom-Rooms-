using System.Text.Json.Serialization;

namespace DuoParty;

/// <summary>One audio track listed in the Supabase music_tracks table.</summary>
public sealed class MusicTrack
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("artist_name")]
    public string ArtistName { get; set; } = string.Empty;

    [JsonPropertyName("album_name")]
    public string AlbumName { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public int? DurationSeconds { get; set; }

    [JsonPropertyName("storage_path")]
    public string StoragePath { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = "owner_upload";
}
