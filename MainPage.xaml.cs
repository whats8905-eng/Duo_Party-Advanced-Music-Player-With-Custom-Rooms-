using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace DuoParty;

public partial class MainPage : ContentPage
{
    private bool _isRomantic;
    private bool _introPlayed;
    private string _generatedCode = "";
    private string _generatedRoomId = "";
    private CancellationTokenSource? _titleTypingCts;

    private const string AppTitle = "UK PAPA's Music player";
    private const string CopyIcon = "📋";

    public MainPage()
    {
        InitializeComponent();

        Title = AppTitle;
        BrandName.Text = "";

        ApplyTheme();
        AttachButtonFeedback(Content);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        _titleTypingCts?.Cancel();
        _titleTypingCts?.Dispose();
        _titleTypingCts = new CancellationTokenSource();

        _ = RunTitleTypewriterAsync(_titleTypingCts.Token);

        if (!_introPlayed)
        {
            _introPlayed = true;
            _ = AnimateHomeCopyAsync();
        }
    }

    protected override void OnDisappearing()
    {
        _titleTypingCts?.Cancel();
        _titleTypingCts?.Dispose();
        _titleTypingCts = null;

        base.OnDisappearing();
    }

    private async Task RunTitleTypewriterAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                for (int i = 1; i <= AppTitle.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    BrandName.Text = AppTitle.Substring(0, i) + "|";
                    await Task.Delay(85, token);
                }

                for (int i = 0; i < 8; i++)
                {
                    token.ThrowIfCancellationRequested();

                    BrandName.Text = i % 2 == 0
                        ? AppTitle + "|"
                        : AppTitle;

                    await Task.Delay(400, token);
                }

                for (int i = AppTitle.Length - 1; i >= 0; i--)
                {
                    token.ThrowIfCancellationRequested();
                    BrandName.Text = AppTitle.Substring(0, i) + "|";
                    await Task.Delay(38, token);
                }

                BrandName.Text = "|";
                await Task.Delay(350, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal when the homepage disappears.
        }
    }

    private async Task AnimateHomeCopyAsync()
    {
        var targets = new List<(Action<string> Set, string Text)>
        {
            (text => Tagline.Text = text, "Your little music space"),
            (text => ThemeHeading.Text = text, "Choose your vibe"),
            (text => MintThemeButton.Text = text, "🌿 Mint Pulse"),
            (text => RomanticThemeButton.Text = text, "🎀 Romantic"),
            (text => EyebrowLabel.Text = text, "Made for your favourite person"),
            (text => HeroTitle.Text = text, "Listen together."),
            (text => HeroSubtitle.Text = text,
                "Create a private room, share your code, and enjoy music together."),
            (text => CardTitle.Text = text, "Start your duo room"),
            (text => CardSubtitle.Text = text,
                "Generate a code for your friend, or enter a code they've shared with you."),
            (text => GenerateButton.Text = text, "＋  Generate a duo code"),
            (text => CodePrompt.Text = text, "Already have a duo code?"),
            (text => JoinCodeEntry.Placeholder = text, "Enter your friend's code"),
            (text => JoinButton.Text = text, "Join room"),
            (text => ListenAloneButton.Text = text, "♫  Listen alone"),
            (text => InfoButton.Text = text, "ⓘ  How does this work?"),
            (text => RequestSongHeading.Text = text, "Request a song"),
            (text => RequestSongSubtitle.Text = text,
                "Can't find a track in the library? Add its name to the request list."),
            (text => RequestSongButton.Text = text, "♫  Submit song request"),
            (text => FooterLabel.Text = text,
                "A little room for your shared soundtrack.")
        };

        foreach (var target in targets)
            target.Set("");

        var animations = new List<Task>();

        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];

            animations.Add(TypewriteTextAsync(
                target.Set, target.Text, i * 45, 17));
        }

        await Task.WhenAll(animations);
    }

    private static async Task TypewriteTextAsync(
        Action<string> setText,
        string text,
        int initialDelayMs = 0,
        int charDelayMs = 18)
    {
        if (initialDelayMs > 0)
            await Task.Delay(initialDelayMs);

        setText("");

        for (int i = 1; i <= text.Length; i++)
        {
            setText(text.Substring(0, i));
            await Task.Delay(charDelayMs);
        }
    }

    private void AttachButtonFeedback(View? view)
    {
        if (view is null)
            return;

        if (view is Button button)
        {
            button.Pressed += OnButtonPressed;
            button.Released += OnButtonReleased;
        }

        if (view is Layout layout)
        {
            foreach (var child in layout.Children)
            {
                if (child is View childView)
                    AttachButtonFeedback(childView);
            }
        }
        else if (view is ScrollView scrollView)
        {
            AttachButtonFeedback(scrollView.Content);
        }
        else if (view is Border border)
        {
            AttachButtonFeedback(border.Content);
        }
    }

    private async void OnButtonPressed(object? sender, EventArgs e)
    {
        if (sender is not Button button)
            return;

        await Task.WhenAll(
            button.ScaleTo(0.94, 65, Easing.CubicOut),
            button.FadeTo(0.82, 65, Easing.CubicOut));
    }

    private async void OnButtonReleased(object? sender, EventArgs e)
    {
        if (sender is not Button button)
            return;

        await Task.WhenAll(
            button.ScaleTo(1.04, 75, Easing.CubicOut),
            button.FadeTo(1, 75, Easing.CubicOut));

        await button.ScaleTo(1, 100, Easing.SpringOut);
    }

    private void OnMintThemeClicked(object sender, EventArgs e)
    {
        _isRomantic = false;
        ApplyTheme();
    }

    private void OnRomanticThemeClicked(object sender, EventArgs e)
    {
        _isRomantic = true;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        Color page;
        Color card;
        Color secondaryCard;
        Color foreground;
        Color muted;
        Color accent;
        Color border;

        if (_isRomantic)
        {
            page = Color.FromArgb("#FFF4F8");
            card = Colors.White;
            secondaryCard = Color.FromArgb("#FCE8F0");
            foreground = Color.FromArgb("#503746");
            muted = Color.FromArgb("#946F80");
            accent = Color.FromArgb("#D57C9F");
            border = Color.FromArgb("#F0CFDC");
        }
        else
        {
            page = Color.FromArgb("#101915");
            card = Color.FromArgb("#17251F");
            secondaryCard = Color.FromArgb("#1E2E26");
            foreground = Color.FromArgb("#F1F5F1");
            muted = Color.FromArgb("#ACBDB5");
            accent = Color.FromArgb("#9ADFC2");
            border = Color.FromArgb("#2C463A");
        }

        BackgroundColor = page;

        LogoBox.Background = new SolidColorBrush(
            _isRomantic
                ? Color.FromArgb("#F5D7E3")
                : Color.FromArgb("#244336"));

        LogoMark.TextColor = accent;
        BrandName.TextColor = foreground;
        Tagline.TextColor = muted;

        ThemeCard.Background = new SolidColorBrush(card);
        ThemeCard.Stroke = new SolidColorBrush(border);
        ThemeHeading.TextColor = foreground;

        RoomCard.Background = new SolidColorBrush(card);
        RoomCard.Stroke = new SolidColorBrush(border);

        RequestSongCard.Background = new SolidColorBrush(card);
        RequestSongCard.Stroke = new SolidColorBrush(border);
        RequestSongHeading.TextColor = foreground;
        RequestSongSubtitle.TextColor = muted;
        SongTitleEntry.BackgroundColor = secondaryCard;
        SongTitleEntry.TextColor = foreground;
        SongTitleEntry.PlaceholderColor = muted;
        SongArtistEntry.BackgroundColor = secondaryCard;
        SongArtistEntry.TextColor = foreground;
        SongArtistEntry.PlaceholderColor = muted;
        RequestSongButton.BackgroundColor = accent;
        RequestSongButton.TextColor = _isRomantic
            ? Color.FromArgb("#65364C")
            : Color.FromArgb("#12251D");
        RequestSongStatusLabel.TextColor = accent;

        EyebrowLabel.TextColor = accent;
        HeroTitle.TextColor = foreground;
        HeroSubtitle.TextColor = muted;
        CardTitle.TextColor = foreground;
        CardSubtitle.TextColor = muted;
        CodePrompt.TextColor = muted;
        DuoCodeLabel.TextColor = accent;
        GeneratedCodeHintLabel.TextColor = muted;
        FooterLabel.TextColor = muted;

        CopyCodeButton.BackgroundColor = secondaryCard;
        CopyCodeButton.TextColor = accent;

        MintThemeButton.BackgroundColor = _isRomantic
            ? Color.FromArgb("#FCEAF1")
            : Color.FromArgb("#29483A");

        MintThemeButton.TextColor = _isRomantic
            ? Color.FromArgb("#795267")
            : Color.FromArgb("#C5F0DD");

        RomanticThemeButton.BackgroundColor = _isRomantic
            ? Color.FromArgb("#F1C7D8")
            : Color.FromArgb("#2C2330");

        RomanticThemeButton.TextColor = _isRomantic
            ? Color.FromArgb("#71374F")
            : Color.FromArgb("#F2C0D8");

        GenerateButton.BackgroundColor = accent;
        GenerateButton.TextColor = _isRomantic
            ? Color.FromArgb("#65364C")
            : Color.FromArgb("#12251D");

        EnterGeneratedRoomButton.BackgroundColor = accent;
        EnterGeneratedRoomButton.TextColor = _isRomantic
            ? Color.FromArgb("#65364C")
            : Color.FromArgb("#12251D");

        JoinCodeEntry.BackgroundColor = secondaryCard;
        JoinCodeEntry.TextColor = foreground;
        JoinCodeEntry.PlaceholderColor = muted;

        JoinButton.BackgroundColor = secondaryCard;
        JoinButton.TextColor = foreground;
        JoinButton.BorderColor = accent;

        ListenAloneButton.BackgroundColor = secondaryCard;
        ListenAloneButton.TextColor = foreground;
        InfoButton.TextColor = muted;
    }

    private async Task OpenCommandRoomAsync(
        string code, string roomId = "")
    {
        await Shell.Current.GoToAsync(
            nameof(CommandRoomPage),
            new Dictionary<string, object>
            {
                ["isRomantic"] = _isRomantic,
                ["roomCode"] = code,
                ["roomId"] = roomId
            });
    }

    private async void OnGenerateCodeClicked(object sender, EventArgs e)
    {
        if (!GenerateButton.IsEnabled)
            return;

        GenerateButton.IsEnabled = false;
        GenerateButton.Text = "Creating room...";
        GeneratedCodeRow.IsVisible = false;
        EnterGeneratedRoomButton.IsVisible = false;
        _generatedCode = "";
        _generatedRoomId = "";

        try
        {
            // This creates a real database room and adds you as a member.
            DuoRoomInfo room =
                await SupabaseService.CreateDuoRoomAsync("UK PAPA");

            _generatedCode = room.RoomCode;
            _generatedRoomId = room.RoomId;

            CopyCodeButton.Text = CopyIcon;
            GeneratedCodeHintLabel.Text = "Share this code with your friend.";
            GeneratedCodeRow.IsVisible = true;

            await TypewriteTextAsync(
                text => DuoCodeLabel.Text = text,
                $"Your duo code: {_generatedCode}",
                charDelayMs: 25);

            EnterGeneratedRoomButton.IsVisible = true;

            await TypewriteTextAsync(
                text => EnterGeneratedRoomButton.Text = text,
                "Enter my room →",
                charDelayMs: 20);
        }
        catch (Exception ex)
        {
            GeneratedCodeRow.IsVisible = false;
            await DisplayAlert(
                "Could not create room",
                ex.Message,
                "OK");
        }
        finally
        {
            GenerateButton.IsEnabled = true;
            GenerateButton.Text = "＋  Generate a duo code";
        }
    }

    private async void OnCopyRoomCodeClicked(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_generatedCode))
            return;

        try
        {
            await Clipboard.Default.SetTextAsync(_generatedCode);

            CopyCodeButton.Text = "✓";
            GeneratedCodeHintLabel.Text = "Copied! Share it with your friend.";

            await Task.Delay(1500);

            CopyCodeButton.Text = CopyIcon;
            GeneratedCodeHintLabel.Text = "Share this code with your friend.";
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Couldn't copy code",
                $"Please copy this code manually: {_generatedCode}\n\n{ex.Message}",
                "OK");
        }
    }

    private async void OnEnterGeneratedRoomClicked(
        object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_generatedCode) ||
            string.IsNullOrWhiteSpace(_generatedRoomId))
        {
            await DisplayAlert(
                "Create a room first",
                "Tap Generate a duo code before entering your room.",
                "OK");
            return;
        }

        await OpenCommandRoomAsync(
            _generatedCode, _generatedRoomId);
    }

    private async void OnJoinClicked(object sender, EventArgs e)
    {
        string code = (JoinCodeEntry.Text ?? "")
            .Trim()
            .ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(code))
        {
            await DisplayAlert(
                "Enter a code",
                "Type the duo code your friend shared with you.",
                "OK");
            return;
        }

        JoinButton.IsEnabled = false;
        JoinButton.Text = "Joining...";

        try
        {
            DuoRoomInfo room =
                await SupabaseService.JoinDuoRoomAsync(code, "Friend");

            await OpenCommandRoomAsync(
                room.RoomCode, room.RoomId);
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Could not join room",
                ex.Message,
                "OK");
        }
        finally
        {
            JoinButton.IsEnabled = true;
            JoinButton.Text = "Join room";
        }
    }

    private async void OnRequestSongClicked(object sender, EventArgs e)
    {
        string title = (SongTitleEntry.Text ?? string.Empty).Trim();
        string artist = (SongArtistEntry.Text ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(title))
        {
            await DisplayAlert(
                "Enter a song name",
                "Type the song name first. Artist name is optional.",
                "OK");
            SongTitleEntry.Focus();
            return;
        }

        RequestSongButton.IsEnabled = false;
        RequestSongButton.Text = "Saving request...";
        RequestSongStatusLabel.IsVisible = false;

        try
        {
            await SongRequestApi.SubmitAsync(title, artist);

            RequestSongStatusLabel.Text =
                "✓ Request saved! Check the song_requests table in Supabase. If it isn't in the library, source a licensed copy and upload it.";
            RequestSongStatusLabel.IsVisible = true;
            SongTitleEntry.Text = string.Empty;
            SongArtistEntry.Text = string.Empty;

            await DisplayAlert(
                "Song request saved",
                "Your request has been added to Supabase. Requests that aren't already in the library can be reviewed and added after a licensed audio file is obtained.",
                "OK");
        }
        catch (Exception ex)
        {
            RequestSongStatusLabel.Text = "Couldn't save the request. Check your connection and Supabase setup.";
            RequestSongStatusLabel.IsVisible = true;
            await DisplayAlert(
                "Request failed",
                ex.Message,
                "OK");
        }
        finally
        {
            RequestSongButton.IsEnabled = true;
            RequestSongButton.Text = "♫  Submit song request";
        }
    }

    private async void OnListenAloneClicked(object sender, EventArgs e)
    {
        await OpenCommandRoomAsync("SOLO");
    }

    private async void OnInfoClicked(object sender, EventArgs e)
    {
        await DisplayAlert(
            "Welcome to UK PAPA's Music player",
            "Generate a code to create a room, then share it with your friend. Your friend can enter that code to join. You can also choose Listen alone.\n\nRealtime chat already uses Supabase. Song requests are saved to Supabase; the online catalogue and synchronized audio player will be connected in the next stage.",
            "Got it");
    }
}
