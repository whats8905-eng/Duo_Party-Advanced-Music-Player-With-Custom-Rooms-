using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace DuoParty;

/// <summary>
/// Loads public-read track metadata from Supabase and caches the selected audio locally.
/// Only use this public-bucket approach for audio you have permission to distribute.
/// </summary>
public static class MusicLibraryService
{
    private const string SupabaseUrl = "https://pxvaaxskbkmiabfmyltp.supabase.co";

    // Paste the same PUBLIC / PUBLISHABLE (or legacy anon) key used by your working
    // SupabaseService.cs or SongRequestApi.cs. Never use a service_role or secret key.
    private const string SupabasePublishableKey = "sb_publishable_aiyoITFPYbQjwmKyMBDDmg_4hFwQ-Vb";
    private const string BucketName = "ukpapa-music";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<List<MusicTrack>> LoadAvailableTracksAsync()
    {
        EnsureConfigured();

        string url = $"{SupabaseUrl}/rest/v1/music_tracks" +
                     "?select=id,title,artist_name,album_name,duration_seconds,storage_path,source" +
                     "&is_available=eq.true&order=title.asc&limit=500";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("apikey", SupabasePublishableKey);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request);
        string body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Supabase catalogue request failed ({(int)response.StatusCode} {response.ReasonPhrase}). " +
                $"Check the SQL read policy and table name. Details: {body}");
        }

        List<MusicTrack> tracks = JsonSerializer.Deserialize<List<MusicTrack>>(body, JsonOptions) ?? new();
        return tracks
            .Where(t => !string.IsNullOrWhiteSpace(t.Id) &&
                        !string.IsNullOrWhiteSpace(t.Title) &&
                        !string.IsNullOrWhiteSpace(t.StoragePath))
            .ToList();
    }

    public static async Task<string> DownloadTrackToCacheAsync(MusicTrack track)
    {
        EnsureConfigured();

        if (string.IsNullOrWhiteSpace(track.StoragePath))
            throw new InvalidOperationException("This song doesn't have a storage_path in Supabase.");

        string safeId = string.Concat(track.Id.Select(c =>
            char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
        string extension = Path.GetExtension(track.StoragePath);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length > 8)
            extension = ".audio";

        string cacheDirectory = FileSystem.CacheDirectory;
        Directory.CreateDirectory(cacheDirectory);
        string cachePath = Path.Combine(cacheDirectory, $"ukpapa_{safeId}{extension}");

        // Reuse a completed cached file so the same song doesn't download every time.
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0)
            return cachePath;

        string url = BuildPublicAudioUrl(track.StoragePath);
        string temporaryPath = cachePath + ".download";

        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
            {
                string details = await response.Content.ReadAsStringAsync();
                throw new InvalidOperationException(
                    $"Audio download failed ({(int)response.StatusCode} {response.ReasonPhrase}). " +
                    $"Check that the file exists at '{track.StoragePath}' in the '{BucketName}' bucket. Details: {details}");
            }

            await using Stream input = await response.Content.ReadAsStreamAsync();
            await using (var output = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(output);
            }

            if (!File.Exists(temporaryPath) || new FileInfo(temporaryPath).Length == 0)
                throw new InvalidOperationException("Supabase returned an empty audio file.");

            File.Move(temporaryPath, cachePath, overwrite: true);
            return cachePath;
        }
        catch
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            throw;
        }
    }

    private static string BuildPublicAudioUrl(string storagePath)
    {
        string escapedPath = string.Join("/", storagePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));

        return $"{SupabaseUrl}/storage/v1/object/public/{BucketName}/{escapedPath}";
    }

    private static void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(SupabasePublishableKey) ||
            SupabasePublishableKey == "PASTE_YOUR_EXISTING_PUBLIC_OR_PUBLISHABLE_KEY_HERE")
        {
            throw new InvalidOperationException(
                "Open MusicLibraryService.cs and paste your existing public/publishable Supabase key into SupabasePublishableKey. " +
                "Do not use a service_role or secret key.");
        }
    }
}
