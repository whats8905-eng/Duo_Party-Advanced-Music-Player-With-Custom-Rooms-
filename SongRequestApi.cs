using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace DuoParty;

/// <summary>
/// Sends homepage song requests to Supabase using the project's public/publishable key.
/// Do not place a service_role or secret key in this app.
/// </summary>
public static class SongRequestApi
{
    private const string SupabaseUrl = "https://pxvaaxskbkmiabfmyltp.supabase.co";

    // Copy the PUBLIC / PUBLISHABLE (or legacy anon) key from the existing
    // SupabaseService.cs in your project. Never use a service_role/secret key.
    private const string SupabasePublishableKey = "sb_publishable_aiyoITFPYbQjwmKyMBDDmg_4hFwQ-Vb";

    private static readonly HttpClient Http = new();

    public static async Task SubmitAsync(string songTitle, string artistName)
    {
        if (string.IsNullOrWhiteSpace(songTitle))
            throw new ArgumentException("Song name is required.", nameof(songTitle));

        if (SupabasePublishableKey == "PASTE_YOUR_EXISTING_PUBLIC_OR_PUBLISHABLE_KEY_HERE" ||
            string.IsNullOrWhiteSpace(SupabasePublishableKey))
        {
            throw new InvalidOperationException(
                "Open SongRequestApi.cs and paste the same public/publishable Supabase key used by your existing SupabaseService.cs. Do not use a service_role or secret key.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{SupabaseUrl}/rest/v1/song_requests");

        request.Headers.TryAddWithoutValidation("apikey", SupabasePublishableKey);
        request.Headers.TryAddWithoutValidation("Prefer", "return=minimal");
        request.Content = JsonContent.Create(new
        {
            song_title = songTitle.Trim(),
            artist_name = (artistName ?? string.Empty).Trim(),
            source_app = "UK PAPA's Music player"
        });

        using HttpResponseMessage response = await Http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            string details = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"Supabase returned {(int)response.StatusCode} ({response.ReasonPhrase}). {details}");
        }
    }
}
