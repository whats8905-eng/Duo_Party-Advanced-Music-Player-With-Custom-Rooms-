
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Dispatching;
using Plugin.Maui.Audio;

namespace DuoParty;

public partial class CommandRoomPage : ContentPage, IQueryAttributable
{
    // Playback changes travel through the existing room-member-protected messages table.
    // The reserved prefix is intercepted and never shown as a chat bubble.
    private const string PlaybackSyncPrefix = "__UKPAPA_PLAYBACK_V1__:";
    private static readonly JsonSerializerOptions PlaybackJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _playbackSyncGate = new(1, 1);
    private readonly SemaphoreSlim _chatInitializationGate = new(1, 1);
    private readonly SemaphoreSlim _commandExecutionGate = new(1, 1);
    private int _chatLifecycleVersion;
    private bool _roomPageActive;
    private DateTime _lastAppliedPlaybackCreatedAtUtc = DateTime.MinValue;
    private DateTime _lastDriftCorrectionUtc = DateTime.MinValue;
    private PlaybackSyncPayload? _latestSharedPlaybackPayload;

    private bool _isRomantic;
    private bool _isPlaying = false;
    private string _roomCode = "DEMO";
    private string _roomId = "";
    private string _currentSong = "Choose a song from your library";
    private string _activeChatRoomId = "";
    private bool _isSendingMessage;
    private bool _isRequestingSong;
    private bool _isLoadingLibrary;
    private bool _tracksLoaded;
    private IAudioPlayer? _audioPlayer;
    private Stream? _audioStream;
    private IDispatcherTimer? _playbackTimer;
    private MusicTrack? _currentTrack;
    private List<MusicTrack> _allTracks = new();
    private bool _isApplyingRemotePlayback;

    private CancellationTokenSource? _fallCts;
    private readonly RomanticWallpaperDrawable _wallpaperDrawable = new();
    private readonly HashSet<Guid> _displayedMessageIds = new();

    private readonly List<string> _queue = new()
    {
        "Husn",
        "Iktara"
    };

    private bool IsLiveRoom =>
        _roomCode != "SOLO" && Guid.TryParse(_roomId, out _);

    public CommandRoomPage()
    {
        InitializeComponent();

        WallpaperCanvas.Drawable = _wallpaperDrawable;

        ApplyTheme();
        RefreshRoomLabels();
        UpdateSongLabels();
        UpdatePlaybackButtons();
        LoadSampleMessages();
        AttachButtonFeedback(RootGrid);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("isRomantic", out var themeValue) &&
            bool.TryParse(themeValue?.ToString(), out bool romantic))
        {
            _isRomantic = romantic;
        }

        if (query.TryGetValue("roomCode", out var codeValue))
            _roomCode = codeValue?.ToString() ?? "DEMO";

        if (query.TryGetValue("roomId", out var roomIdValue))
            _roomId = roomIdValue?.ToString() ?? "";

        ApplyTheme();
        RefreshRoomLabels();

        if (IsLiveRoom)
            MessagesStack.Children.Clear();
        else
            LoadSampleMessages();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _roomPageActive = true;

        if (_isRomantic)
            StartFallingDecorations();

        if (IsLiveRoom && _activeChatRoomId != _roomId)
            _ = InitializeLiveChatAsync(_roomId);
    }

    protected override void OnDisappearing()
    {
        _roomPageActive = false;
        Interlocked.Increment(ref _chatLifecycleVersion);
        StopFallingDecorations();

        SupabaseService.StopMessageSubscription();
        _activeChatRoomId = "";
        _lastAppliedPlaybackCreatedAtUtc = DateTime.MinValue;
        _latestSharedPlaybackPayload = null;
        ReleaseAudioResources();
        _isPlaying = false;
        UpdatePlaybackButtons();

        base.OnDisappearing();
    }

    private void ApplyTheme()
    {
        Color page;
        Color card;
        Color inset;
        Color foreground;
        Color muted;
        Color accent;
        Color border;

        if (_isRomantic)
        {
            page = Color.FromArgb("#F7D8E3");
            card = Color.FromArgb("#FFF7FA");
            inset = Color.FromArgb("#FCEAF1");
            foreground = Color.FromArgb("#573747");
            muted = Color.FromArgb("#8A6878");
            accent = Color.FromArgb("#C65F88");
            border = Color.FromArgb("#E8B4C8");
        }
        else
        {
            page = Color.FromArgb("#101915");
            card = Color.FromArgb("#17251F");
            inset = Color.FromArgb("#1E2E26");
            foreground = Color.FromArgb("#F1F5F1");
            muted = Color.FromArgb("#ACBDB5");
            accent = Color.FromArgb("#9ADFC2");
            border = Color.FromArgb("#2C463A");
        }

        BackgroundColor = page;
        RootGrid.BackgroundColor = page;
        RoomLayout.BackgroundColor = Colors.Transparent;
        FullPlayerLayout.BackgroundColor = Colors.Transparent;

        WallpaperCanvas.IsVisible = _isRomantic;
        WallpaperCanvas.Invalidate();
        FallingLayer.IsVisible = _isRomantic;

        RoomBackButton.BackgroundColor = inset;
        RoomBackButton.TextColor = foreground;
        FullPlayerBackButton.BackgroundColor = inset;
        FullPlayerBackButton.TextColor = foreground;

        RoomTitle.TextColor = foreground;
        RoomCodeLabel.TextColor = muted;
        CopyRoomCodeButton.BackgroundColor = inset;
        CopyRoomCodeButton.TextColor = accent;
        StatusBadge.Background = new SolidColorBrush(card);
        StatusBadge.Stroke = new SolidColorBrush(border);
        StatusLabel.TextColor = accent;

        MiniPlayerCard.Background = new SolidColorBrush(card);
        MiniPlayerCard.Stroke = new SolidColorBrush(border);
        MiniArtwork.Background = new SolidColorBrush(
            _isRomantic ? Color.FromArgb("#EFAFC6") : inset);
        MiniSongTitle.TextColor = foreground;
        MiniSongSubtitle.TextColor = muted;
        MiniPlayButton.BackgroundColor = inset;
        MiniPlayButton.TextColor = accent;

        RequestSongPromoCard.Background = new SolidColorBrush(card);
        RequestSongPromoCard.Stroke = new SolidColorBrush(border);
        RequestSongPromoTitle.TextColor = foreground;
        RequestSongPromoSubtitle.TextColor = muted;
        RequestSongPromoButton.BackgroundColor = accent;
        RequestSongPromoButton.TextColor = _isRomantic
            ? Color.FromArgb("#65364C")
            : Color.FromArgb("#12251D");

        ComposerBorder.Background = new SolidColorBrush(card);
        ComposerBorder.Stroke = new SolidColorBrush(border);
        MessageEntry.TextColor = foreground;
        MessageEntry.PlaceholderColor = muted;
        ComposerHint.TextColor = muted;
        SendButton.BackgroundColor = accent;
        SendButton.TextColor = Colors.White;

        FullArtworkBox.Background = new SolidColorBrush(inset);
        FullArtworkBox.Stroke = new SolidColorBrush(border);
        FullArtworkLabel.TextColor = accent;
        FullSongTitle.TextColor = foreground;
        FullArtistLabel.TextColor = muted;
        FullProgressBar.ProgressColor = accent;
        FullProgressBar.BackgroundColor = border;
        ElapsedLabel.TextColor = muted;
        DurationLabel.TextColor = muted;
        FullPlayButton.BackgroundColor = accent;
        FullPlayButton.TextColor = Colors.White;
        PlayerHint.TextColor = muted;

        FullPlayerRequestSongPromoCard.Background = new SolidColorBrush(card);
        FullPlayerRequestSongPromoCard.Stroke = new SolidColorBrush(border);
        FullPlayerRequestSongPromoText.TextColor = foreground;
        FullPlayerRequestSongPromoButton.BackgroundColor = accent;
        FullPlayerRequestSongPromoButton.TextColor = _isRomantic
            ? Color.FromArgb("#65364C")
            : Color.FromArgb("#12251D");

        BrowseLibraryButton.BackgroundColor = inset;
        BrowseLibraryButton.TextColor = accent;
        LibraryPanel.BackgroundColor = page;
        LibraryBackButton.BackgroundColor = inset;
        LibraryBackButton.TextColor = foreground;
        RefreshLibraryButton.BackgroundColor = inset;
        RefreshLibraryButton.TextColor = accent;
        LibraryTitleLabel.TextColor = foreground;
        LibrarySearchEntry.BackgroundColor = card;
        LibrarySearchEntry.TextColor = foreground;
        LibrarySearchEntry.PlaceholderColor = muted;
        LibraryStatusLabel.TextColor = muted;
        ConfigureLibraryItemTemplate(card, foreground, muted, border);
    }

    private void ConfigureLibraryItemTemplate(Color card, Color foreground, Color muted, Color border)
    {
        TrackCollection.ItemTemplate = new DataTemplate(() =>
        {
            var title = new Label
            {
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
                TextColor = foreground,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            title.SetBinding(Label.TextProperty, nameof(MusicTrack.Title));

            var artist = new Label
            {
                FontSize = 12,
                TextColor = muted,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            artist.SetBinding(Label.TextProperty, nameof(MusicTrack.ArtistName));

            var icon = new Label
            {
                Text = "▶",
                FontSize = 18,
                TextColor = foreground,
                VerticalTextAlignment = TextAlignment.Center,
                HorizontalTextAlignment = TextAlignment.Center,
                WidthRequest = 28
            };

            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                ColumnSpacing = 12,
                Children = { new VerticalStackLayout { Spacing = 3, Children = { title, artist } }, icon }
            };
            Grid.SetColumn(icon, 1);

            return new Border
            {
                Padding = new Thickness(13, 10),
                Margin = new Thickness(0, 3),
                Background = new SolidColorBrush(card),
                Stroke = new SolidColorBrush(border),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14) },
                Content = row
            };
        });
    }

    // Connect to a room, load its history and listen for new messages.
    // Rejoin is serialized and gets one clean retry if Realtime returns a push timeout.
    private async Task InitializeLiveChatAsync(string roomId)
    {
        await _chatInitializationGate.WaitAsync();
        int lifecycleVersion = Volatile.Read(ref _chatLifecycleVersion);

        try
        {
            if (!IsCurrentChatPage(roomId, lifecycleVersion))
                return;

            if (_activeChatRoomId == roomId)
                return;

            Exception? lastError = null;

            for (int attempt = 1; attempt <= 2; attempt++)
            {
                if (!IsCurrentChatPage(roomId, lifecycleVersion))
                    return;

                if (attempt > 1)
                {
                    SupabaseService.StopMessageSubscription();
                    await Task.Delay(1500);
                    if (!IsCurrentChatPage(roomId, lifecycleVersion))
                        return;
                }

                _activeChatRoomId = "";
                _displayedMessageIds.Clear();
                MessagesStack.Children.Clear();

                try
                {
                    // Subscribe first so new messages aren't missed during history loading.
                    await SupabaseService.SubscribeToRoomMessagesAsync(
                        roomId,
                        message =>
                        {
                            Dispatcher.Dispatch(() =>
                            {
                                if (_roomPageActive && _activeChatRoomId == roomId)
                                    _ = ProcessIncomingRoomMessageAsync(message);
                            });
                        });

                    if (!IsCurrentChatPage(roomId, lifecycleVersion))
                    {
                        SupabaseService.StopMessageSubscription();
                        return;
                    }

                    // Mark active only after the subscription call succeeded.
                    _activeChatRoomId = roomId;

                    List<ChatMessageRecord> history =
                        await SupabaseService.LoadRecentMessagesAsync(roomId);

                    if (!IsCurrentChatPage(roomId, lifecycleVersion))
                        return;

                    foreach (ChatMessageRecord message in history)
                    {
                        if (!IsPlaybackSyncMessage(message.Body))
                            DisplayDatabaseMessage(message);
                    }

                    // Restore the last shared state without displaying control records in chat.
                    ChatMessageRecord? latestPlaybackEvent = history
                        .Where(m => IsPlaybackSyncMessage(m.Body))
                        .OrderByDescending(m => ToUtc(m.CreatedAt))
                        .FirstOrDefault();

                    if (latestPlaybackEvent is not null)
                        await ApplySharedPlaybackMessageAsync(latestPlaybackEvent);

                    if (!IsCurrentChatPage(roomId, lifecycleVersion))
                        return;

                    if (MessagesStack.Children.Count == 0)
                    {
                        AddMessage(
                            "Room connected. Send your first message!",
                            false,
                            "Neon Duo");
                    }

                    RefreshRoomLabels();
                    await ScrollToBottomAsync();
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    SupabaseService.StopMessageSubscription();
                    if (_activeChatRoomId == roomId)
                        _activeChatRoomId = "";

                    if (!IsCurrentChatPage(roomId, lifecycleVersion))
                        return;
                }
            }

            if (IsCurrentChatPage(roomId, lifecycleVersion))
            {
                MessagesStack.Children.Clear();
                AddMessage(
                    $"Couldn't load live chat after retry. {lastError?.Message ?? "Realtime connection failed."}",
                    false,
                    "Neon Duo");
                RefreshRoomLabels();
                await ScrollToBottomAsync();
            }
        }
        finally
        {
            _chatInitializationGate.Release();
        }
    }

    private bool IsCurrentChatPage(string roomId, int lifecycleVersion) =>
        _roomPageActive &&
        Volatile.Read(ref _chatLifecycleVersion) == lifecycleVersion &&
        IsLiveRoom &&
        string.Equals(_roomId, roomId, StringComparison.OrdinalIgnoreCase);

    private static bool IsPlaybackSyncMessage(string? body) =>
        !string.IsNullOrWhiteSpace(body) && body.StartsWith(PlaybackSyncPrefix, StringComparison.Ordinal);

    private async Task ProcessIncomingRoomMessageAsync(ChatMessageRecord message)
    {
        if (IsPlaybackSyncMessage(message.Body))
        {
            if (Guid.TryParse(SupabaseService.CurrentUserId, out Guid ownId) && message.SenderId == ownId)
                return;

            await ApplySharedPlaybackMessageAsync(message);
            return;
        }

        DisplayDatabaseMessage(message);
    }

    private async Task ApplySharedPlaybackMessageAsync(ChatMessageRecord message)
    {
        if (!IsLiveRoom || !IsPlaybackSyncMessage(message.Body))
            return;

        // History restoration may legitimately replay our own last state after reopening the room.
        // Realtime self-echoes are filtered by ProcessIncomingRoomMessageAsync before this method.
        await _playbackSyncGate.WaitAsync();
        try
        {
            DateTime eventCreatedAtUtc = ToUtc(message.CreatedAt);
            if (eventCreatedAtUtc <= _lastAppliedPlaybackCreatedAtUtc)
                return;

            PlaybackSyncPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<PlaybackSyncPayload>(
                    message.Body.Substring(PlaybackSyncPrefix.Length), PlaybackJsonOptions);
            }
            catch (JsonException)
            {
                return;
            }

            if (payload is null || string.IsNullOrWhiteSpace(payload.TrackId) ||
                !double.IsFinite(payload.PositionSeconds) || payload.PositionSeconds < 0)
                return;

            _lastAppliedPlaybackCreatedAtUtc = eventCreatedAtUtc;
            _latestSharedPlaybackPayload = payload;
            _lastDriftCorrectionUtc = DateTime.UtcNow;

            if (!_tracksLoaded)
                await EnsureLibraryLoadedAsync();

            MusicTrack? track = _allTracks.FirstOrDefault(t =>
                string.Equals(t.Id, payload.TrackId, StringComparison.OrdinalIgnoreCase));

            if (track is null)
            {
                _tracksLoaded = false;
                await EnsureLibraryLoadedAsync(forceRefresh: true);
                track = _allTracks.FirstOrDefault(t =>
                    string.Equals(t.Id, payload.TrackId, StringComparison.OrdinalIgnoreCase));
            }

            if (track is null)
            {
                PlayerHint.Text = "Your friend selected a track that isn't in your library yet.";
                return;
            }

            _isApplyingRemotePlayback = true;
            try
            {
                if (_currentTrack is null ||
                    !string.Equals(_currentTrack.Id, track.Id, StringComparison.OrdinalIgnoreCase) ||
                    _audioPlayer is null)
                {
                    await PlayTrackAsync(
                        track,
                        publishSharedState: false,
                        startPositionSeconds: payload.PositionSeconds,
                        shouldPlay: payload.IsPlaying,
                        positionMeasuredAtUtc: payload.SentAtUtc);
                }
                else
                {
                    double targetPosition = payload.PositionSeconds;
                    if (payload.IsPlaying)
                        targetPosition += Math.Max(0, (DateTime.UtcNow - ToUtc(payload.SentAtUtc)).TotalSeconds);

                    double duration = Math.Max(0, _audioPlayer.Duration);
                    if (duration > 0)
                        targetPosition = Math.Clamp(targetPosition, 0, Math.Max(0, duration - 0.25));

                    if (_audioPlayer.CanSeek)
                        _audioPlayer.Seek(targetPosition);

                    if (payload.IsPlaying)
                        _audioPlayer.Play();
                    else
                        _audioPlayer.Pause();

                    _isPlaying = payload.IsPlaying;
                    UpdateSongLabels();
                    UpdatePlaybackButtons();
                    UpdateProgressLabels();
                }

                PlayerHint.Text = payload.IsPlaying
                    ? "Synced with your listening partner"
                    : "Paused in sync with your listening partner";
            }
            finally
            {
                _isApplyingRemotePlayback = false;
            }
        }
        catch (Exception ex)
        {
            PlayerHint.Text = $"Playback sync couldn't apply: {ex.Message}";
        }
        finally
        {
            _playbackSyncGate.Release();
        }
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private sealed class PlaybackSyncPayload
    {
        public string TrackId { get; set; } = string.Empty;
        public double PositionSeconds { get; set; }
        public bool IsPlaying { get; set; }
        public DateTime SentAtUtc { get; set; }
    }

    // Prevent a message appearing twice when history and Realtime overlap.
    private void DisplayDatabaseMessage(ChatMessageRecord message)
    {
        if (message.Id == Guid.Empty ||
            !_displayedMessageIds.Add(message.Id))
        {
            return;
        }

        bool isMine =
            Guid.TryParse(SupabaseService.CurrentUserId, out Guid userId) &&
            message.SenderId == userId;

        AddMessage(
            message.Body,
            isMine,
            isMine ? "You" : "Friend",
            message.CreatedAt);

        _ = ScrollToBottomAsync();
    }

    private void LoadSampleMessages()
    {
        MessagesStack.Children.Clear();

        AddMessage(
            "Hey! Ready for some music? 🎧",
            false,
            "Friend · sample");

        AddMessage(
            "Always. You pick the first song. ♡",
            true,
            "You");
    }

    private void AddMessage(
        string text,
        bool outgoing,
        string sender,
        DateTime? timestamp = null)
    {
        Color foreground = _isRomantic
            ? Color.FromArgb("#4D3945")
            : Color.FromArgb("#F1F5F1");

        Color muted = _isRomantic
            ? Color.FromArgb("#A17D8E")
            : Color.FromArgb("#ACBDB5");

        Color accent = _isRomantic
            ? Color.FromArgb("#A33F6A")
            : Color.FromArgb("#9ADFC2");

        Color bubbleColor = outgoing
            ? (_isRomantic
                ? Color.FromArgb("#F0BFD1")
                : Color.FromArgb("#29483A"))
            : (_isRomantic
                ? Color.FromArgb("#FFFAFC")
                : Color.FromArgb("#17251F"));

        Color bubbleBorder = _isRomantic
            ? Color.FromArgb("#EAC4D3")
            : Color.FromArgb("#2C463A");

        var content = new VerticalStackLayout { Spacing = 4 };

        content.Children.Add(new Label
        {
            Text = sender,
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = accent
        });

        content.Children.Add(new Label
        {
            Text = text,
            FontSize = 15,
            TextColor = foreground,
            LineBreakMode = LineBreakMode.WordWrap
        });

        content.Children.Add(new Label
        {
            Text = (timestamp ?? DateTime.Now).ToLocalTime().ToString("h:mm tt"),
            FontSize = 10,
            HorizontalTextAlignment = TextAlignment.End,
            TextColor = muted
        });

        var bubble = new Border
        {
            Content = content,
            Background = new SolidColorBrush(bubbleColor),
            Stroke = new SolidColorBrush(bubbleBorder),
            StrokeThickness = 1,
            Padding = new Thickness(12, 9),
            MaximumWidthRequest = 320,
            HorizontalOptions = outgoing
                ? LayoutOptions.End
                : LayoutOptions.Start,
            StrokeShape = new RoundRectangle
            {
                CornerRadius = new CornerRadius(16)
            }
        };

        MessagesStack.Children.Add(bubble);
    }

    private void RefreshRoomLabels()
    {
        RoomCodeLabel.Text = _roomCode == "SOLO"
            ? "SOLO LISTENING · LOCAL PREVIEW"
            : $"CODE {_roomCode} · {(_activeChatRoomId == _roomId && IsLiveRoom ? "LIVE CHAT" : "ROOM")}";

        CopyRoomCodeButton.IsVisible = IsLiveRoom;

        StatusLabel.Text = IsLiveRoom && _activeChatRoomId == _roomId
            ? "● LIVE"
            : "● DEMO";
    }

    private void UpdateSongLabels()
    {
        MiniSongTitle.Text = _currentTrack?.Title ?? "Choose a song";
        FullSongTitle.Text = _currentTrack?.Title ?? "Choose a song";
        FullArtistLabel.Text = _currentTrack is null
            ? "Browse your uploaded tracks"
            : string.IsNullOrWhiteSpace(_currentTrack.ArtistName)
                ? "UK PAPA music library"
                : _currentTrack.ArtistName;

        MiniSongSubtitle.Text = _currentTrack is null
            ? "Tap to browse the music library"
            : _isPlaying
                ? (IsLiveRoom ? "Playing in sync · tap to expand" : "Playing · tap to expand")
                : (IsLiveRoom ? "Paused in sync · tap to expand" : "Paused · tap to expand");
    }

    private void UpdatePlaybackButtons()
    {
        string symbol = _isPlaying ? "Ⅱ" : "▶";
        MiniPlayButton.Text = symbol;
        FullPlayButton.Text = symbol;
    }

    private async void OnSendClicked(object sender, EventArgs e)
    {
        await SendCurrentMessageAsync();
    }

    private async void OnMessageCompleted(object sender, EventArgs e)
    {
        await SendCurrentMessageAsync();
    }

    private async Task SendCurrentMessageAsync()
    {
        if (_isSendingMessage)
            return;

        string text = MessageEntry.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(text))
            return;

        _isSendingMessage = true;
        SendButton.IsEnabled = false;
        MessageEntry.Text = "";

        bool isCommand = text.StartsWith("/", StringComparison.Ordinal);
        bool sendWasConfirmed = false;

        try
        {
            if (IsLiveRoom)
            {
                // Bound the wait so an unhealthy connection cannot leave the composer disabled.
                await SupabaseService.SendMessageAsync(_roomId, text)
                    .WaitAsync(TimeSpan.FromSeconds(15));
                sendWasConfirmed = true;
            }
            else
            {
                AddMessage(text, true, "You");
                sendWasConfirmed = true;
            }
        }
        catch (Exception ex)
        {
            AddMessage(
                isCommand
                    ? $"Command couldn't be confirmed in chat; trying it locally. {ex.Message}"
                    : $"Message wasn't confirmed as sent. Check the chat before retrying. {ex.Message}",
                false,
                "Neon Duo");

            // Don't silently lose plain-text drafts. For commands, proceed with the
            // local action even if chat logging timed out; playback sync will report separately.
            if (!isCommand)
                MessageEntry.Text = text;
            await ScrollToBottomAsync();
        }
        finally
        {
            // Release the composer lock BEFORE doing longer work such as downloading /play audio.
            _isSendingMessage = false;
            SendButton.IsEnabled = true;
        }

        if (isCommand)
        {
            // Keep normal command visibility in live chat when the insert succeeds, but don't
            // make message sending wait for library download or the playback sync push.
            _ = ExecuteCommandSafelyAsync(text);
            return;
        }

        if (!IsLiveRoom || !sendWasConfirmed)
            await ScrollToBottomAsync();
    }

    private async Task ExecuteCommandSafelyAsync(string command)
    {
        await _commandExecutionGate.WaitAsync();
        try
        {
            await HandleCommandAsync(command);
        }
        catch (Exception ex)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                AddMessage($"Command failed: {ex.Message}", false, "Neon Duo");
            });
        }
        finally
        {
            _commandExecutionGate.Release();
        }
    }

    private async Task HandleCommandAsync(string command)
    {
        int separator = command.IndexOf(' ');

        string name = (separator < 0
            ? command
            : command.Substring(0, separator)).ToLowerInvariant();

        string argument = separator < 0
            ? ""
            : command.Substring(separator + 1).Trim();

        switch (name)
        {
            case "/play":
                if (string.IsNullOrWhiteSpace(argument))
                {
                    AddMessage("Usage: /play Song Name", false, "Neon Duo");
                    break;
                }

                await EnsureLibraryLoadedAsync();
                MusicTrack? requested = _allTracks.FirstOrDefault(t =>
                    t.Title.Contains(argument, StringComparison.OrdinalIgnoreCase));
                if (requested is null)
                {
                    AddMessage($"I couldn't find '{argument}' in the uploaded music library yet.", false, "Neon Duo");
                    break;
                }

                await PlayTrackAsync(requested);
                AddMessage($"Now playing: {requested.Title}", false, "Neon Duo");
                break;

            case "/add":
                if (string.IsNullOrWhiteSpace(argument))
                {
                    AddMessage("Usage: /add Song Name", false, "Neon Duo");
                    break;
                }

                _queue.Add(argument);
                AddMessage($"Added \"{argument}\" to the demo queue.", false, "Neon Duo");
                break;

            case "/queue":
                string queueText = _queue.Count == 0
                    ? "The demo queue is empty."
                    : "Upcoming songs:\n• " + string.Join("\n• ", _queue);

                AddMessage(queueText, false, "Neon Duo");
                break;

            case "/pause":
                _audioPlayer?.Pause();
                _isPlaying = false;
                UpdateSongLabels();
                UpdatePlaybackButtons();
                await BroadcastPlaybackStateAsync();
                AddMessage(_audioPlayer is null ? "Choose a track from the library first." : "Playback paused.", false, "Neon Duo");
                break;

            case "/resume":
                if (_audioPlayer is not null)
                {
                    _audioPlayer.Play();
                    _isPlaying = true;
                }
                else
                {
                    AddMessage("Choose a track from the library before resuming.", false, "Neon Duo");
                }
                UpdateSongLabels();
                UpdatePlaybackButtons();
                await BroadcastPlaybackStateAsync();
                break;

            case "/skip":
                await AdvanceToNextSongAsync();
                break;

            case "/remove":
                if (int.TryParse(argument, out int number) &&
                    number >= 1 && number <= _queue.Count)
                {
                    string removed = _queue[number - 1];
                    _queue.RemoveAt(number - 1);
                    AddMessage($"Removed \"{removed}\" from the demo queue.", false, "Neon Duo");
                }
                else
                {
                    AddMessage("Usage: /remove 1 (use a queue number).", false, "Neon Duo");
                }
                break;

            case "/sync":
                AddMessage(
                    IsLiveRoom
                        ? "Shared playback is enabled for this duo room. Song changes and play/pause actions from either listener are sent to the other listener."
                        : "Shared playback sync is available in a live duo room.",
                    false, "Neon Duo");
                break;

            case "/help":
                AddMessage(
                    "/play Song Name\n/add Song Name\n/pause\n/resume\n/skip\n/queue\n/remove 1\n/sync\n/help",
                    false, "Neon Duo");
                break;

            default:
                AddMessage(
                    "Unknown command. Type /help to see the available commands.",
                    false, "Neon Duo");
                break;
        }

        await ScrollToBottomAsync();
    }

    private async Task AdvanceToNextSongAsync()
    {
        await EnsureLibraryLoadedAsync();
        if (_allTracks.Count == 0)
        {
            AddMessage("Your music library is empty. Upload a track to Supabase first.", false, "Neon Duo");
            return;
        }

        int currentIndex = _currentTrack is null
            ? -1
            : _allTracks.FindIndex(t => t.Id == _currentTrack.Id);
        int nextIndex = (currentIndex + 1) % _allTracks.Count;

        await PlayTrackAsync(_allTracks[nextIndex]);
    }

    private async Task ScrollToBottomAsync()
    {
        await Task.Delay(50);
        await MessagesScroll.ScrollToAsync(
            MessagesStack, ScrollToPosition.End, false);
    }

    // This small promo is visible in both chat and the full player. It is
    // intentionally unobtrusive, but the button opens a real request form.
    private async void OnRequestSongPromoClicked(object sender, EventArgs e)
    {
        if (_isRequestingSong)
            return;

        _isRequestingSong = true;
        RequestSongPromoButton.IsEnabled = false;
        FullPlayerRequestSongPromoButton.IsEnabled = false;

        try
        {
            string? songTitle = await DisplayPromptAsync(
                "Request a song",
                "What song would you like us to add?",
                accept: "Continue",
                cancel: "Cancel",
                placeholder: "Song title",
                maxLength: 160);

            if (string.IsNullOrWhiteSpace(songTitle))
                return;

            string? artistName = await DisplayPromptAsync(
                "Artist (optional)",
                "Enter the singer or artist if you know it.",
                accept: "Submit request",
                cancel: "Skip",
                placeholder: "Artist name",
                maxLength: 120);

            await SongRequestApi.SubmitAsync(songTitle, artistName ?? string.Empty);

            await DisplayAlert(
                "Request sent 🎵",
                $"Thanks! ‘{songTitle.Trim()}’ has been added to the request list. We’ll check whether we can add it.",
                "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Couldn't send request",
                $"Your request wasn't saved. Please try again.\n\nDetails: {ex.Message}",
                "OK");
        }
        finally
        {
            _isRequestingSong = false;
            RequestSongPromoButton.IsEnabled = true;
            FullPlayerRequestSongPromoButton.IsEnabled = true;
        }
    }

    private void OnMiniPlayerTapped(object sender, TappedEventArgs e)
    {
        RoomLayout.IsVisible = false;
        FullPlayerLayout.IsVisible = true;
    }

    private void OnFullPlayerBackClicked(object sender, EventArgs e)
    {
        FullPlayerLayout.IsVisible = false;
        RoomLayout.IsVisible = true;
    }

    private async void OnTogglePlaybackClicked(object sender, EventArgs e)
    {
        if (_audioPlayer is null)
        {
            await OpenLibraryAsync();
            return;
        }

        if (_audioPlayer.IsPlaying)
        {
            _audioPlayer.Pause();
            _isPlaying = false;
        }
        else
        {
            if (_audioPlayer.CanSeek && _audioPlayer.Duration > 0 &&
                _audioPlayer.CurrentPosition >= _audioPlayer.Duration - 0.5)
                _audioPlayer.Seek(0);
            _audioPlayer.Play();
            _isPlaying = true;
        }

        UpdateSongLabels();
        UpdatePlaybackButtons();
        UpdateProgressLabels();
        await BroadcastPlaybackStateAsync();
    }

    private async void OnNextClicked(object sender, EventArgs e)
    {
        try { await AdvanceToNextSongAsync(); }
        catch (Exception ex) { await DisplayAlert("Couldn't play next track", ex.Message, "OK"); }
    }

    private async void OnPreviousClicked(object sender, EventArgs e)
    {
        try
        {
            await EnsureLibraryLoadedAsync();
            if (_allTracks.Count == 0)
            {
                await OpenLibraryAsync();
                return;
            }

            if (_currentTrack is null)
            {
                await OpenLibraryAsync();
                return;
            }

            int currentIndex = _allTracks.FindIndex(t => t.Id == _currentTrack.Id);
            if (currentIndex <= 0) currentIndex = _allTracks.Count;
            await PlayTrackAsync(_allTracks[currentIndex - 1]);
        }
        catch (Exception ex) { await DisplayAlert("Couldn't play previous track", ex.Message, "OK"); }
    }

    private async void OnBrowseLibraryClicked(object sender, EventArgs e)
    {
        await OpenLibraryAsync();
    }

    private async Task OpenLibraryAsync()
    {
        RoomLayout.IsVisible = false;
        FullPlayerLayout.IsVisible = false;
        LibraryPanel.IsVisible = true;
        await EnsureLibraryLoadedAsync();
    }

    private void OnLibraryBackClicked(object sender, EventArgs e)
    {
        LibraryPanel.IsVisible = false;
        RoomLayout.IsVisible = false;
        FullPlayerLayout.IsVisible = true;
    }

    private async void OnRefreshLibraryClicked(object sender, EventArgs e)
    {
        _tracksLoaded = false;
        await EnsureLibraryLoadedAsync(forceRefresh: true);
    }

    private void OnLibrarySearchTextChanged(object sender, TextChangedEventArgs e)
    {
        FilterLibraryTracks();
    }

    private void OnLibrarySearchCompleted(object sender, EventArgs e)
    {
        FilterLibraryTracks();
    }

    private async void OnTrackSelected(object sender, SelectionChangedEventArgs e)
    {
        MusicTrack? track = e.CurrentSelection.FirstOrDefault() as MusicTrack;
        TrackCollection.SelectedItem = null;
        if (track is null) return;

        try
        {
            LibraryStatusLabel.Text = $"Loading {track.Title}...";
            await PlayTrackAsync(track);
            LibraryPanel.IsVisible = false;
            RoomLayout.IsVisible = false;
            FullPlayerLayout.IsVisible = true;
        }
        catch (Exception ex)
        {
            LibraryStatusLabel.Text = "Couldn't play this track.";
            await DisplayAlert("Couldn't play track", ex.Message, "OK");
        }
    }

    private async Task EnsureLibraryLoadedAsync(bool forceRefresh = false)
    {
        if (_isLoadingLibrary) return;
        if (_tracksLoaded && !forceRefresh)
        {
            FilterLibraryTracks();
            return;
        }

        _isLoadingLibrary = true;
        LibraryStatusLabel.Text = "Loading songs from Supabase...";
        try
        {
            _allTracks = await MusicLibraryService.LoadAvailableTracksAsync();
            _tracksLoaded = true;
            FilterLibraryTracks();
        }
        catch (Exception ex)
        {
            LibraryStatusLabel.Text = "Couldn't load the library. Check your key, SQL policies, and internet connection.";
            await DisplayAlert("Music library unavailable", ex.Message, "OK");
        }
        finally
        {
            _isLoadingLibrary = false;
        }
    }

    private void FilterLibraryTracks()
    {
        if (TrackCollection is null) return;
        string query = LibrarySearchEntry?.Text?.Trim() ?? string.Empty;
        List<MusicTrack> filtered = string.IsNullOrWhiteSpace(query)
            ? _allTracks.ToList()
            : _allTracks.Where(t =>
                t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.ArtistName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                t.AlbumName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        TrackCollection.ItemsSource = filtered;
        LibraryStatusLabel.Text = filtered.Count == 0
            ? (_tracksLoaded ? "No songs match your search yet." : "Library not loaded.")
            : $"{filtered.Count} song{(filtered.Count == 1 ? string.Empty : "s")} available · tap one to play";
    }

    private async Task PlayTrackAsync(
        MusicTrack track,
        bool publishSharedState = true,
        double startPositionSeconds = 0,
        bool shouldPlay = true,
        DateTime? positionMeasuredAtUtc = null)
    {
        PlayerHint.Text = "Preparing audio...";
        string cachedPath = await MusicLibraryService.DownloadTrackToCacheAsync(track);
        Stream newStream = File.OpenRead(cachedPath);
        IAudioPlayer newPlayer;
        try
        {
            newPlayer = AudioManager.Current.CreatePlayer(newStream);
        }
        catch
        {
            newStream.Dispose();
            throw;
        }

        ReleaseAudioResources();
        _audioStream = newStream;
        _audioPlayer = newPlayer;
        _currentTrack = track;
        _currentSong = track.Title;
        _audioPlayer.PlaybackEnded += OnAudioPlaybackEnded;

        double desiredPosition = Math.Max(0, startPositionSeconds);
        if (shouldPlay && positionMeasuredAtUtc.HasValue)
            desiredPosition += Math.Max(0, (DateTime.UtcNow - ToUtc(positionMeasuredAtUtc.Value)).TotalSeconds);

        double duration = Math.Max(0, _audioPlayer.Duration);
        if (duration > 0)
            desiredPosition = Math.Clamp(desiredPosition, 0, Math.Max(0, duration - 0.25));

        if (_audioPlayer.CanSeek && desiredPosition > 0)
            _audioPlayer.Seek(desiredPosition);

        if (shouldPlay)
            _audioPlayer.Play();
        else
            _audioPlayer.Pause();
        _isPlaying = shouldPlay;

        UpdateSongLabels();
        UpdatePlaybackButtons();
        UpdateProgressLabels();
        PlayerHint.Text = IsLiveRoom
            ? (shouldPlay ? "Playing · shared with your listening partner" : "Paused · shared with your listening partner")
            : (shouldPlay ? "Playing from your UK PAPA music library" : "Ready · paused at the shared position");
        StartProgressTimer();

        if (publishSharedState && !_isApplyingRemotePlayback)
            await BroadcastPlaybackStateAsync();
    }

    private async Task BroadcastPlaybackStateAsync()
    {
        if (!IsLiveRoom || _isApplyingRemotePlayback || _currentTrack is null || _audioPlayer is null)
            return;

        var payload = new PlaybackSyncPayload
        {
            TrackId = _currentTrack.Id,
            PositionSeconds = Math.Max(0, _audioPlayer.CurrentPosition),
            IsPlaying = _isPlaying,
            SentAtUtc = DateTime.UtcNow
        };
        _latestSharedPlaybackPayload = payload;
        _lastDriftCorrectionUtc = DateTime.UtcNow;

        string hiddenBody = PlaybackSyncPrefix + JsonSerializer.Serialize(payload, PlaybackJsonOptions);
        try
        {
            // These hidden control records use the room's existing RLS-protected chat channel.
            // ProcessIncomingRoomMessageAsync filters them before they can appear in chat.
            // Bound the wait so a Realtime/PostgREST hiccup can't stall command execution.
            await SupabaseService.SendMessageAsync(_roomId, hiddenBody)
                .WaitAsync(TimeSpan.FromSeconds(8));
            PlayerHint.Text = _isPlaying
                ? "Playing in sync with your listening partner"
                : "Paused in sync with your listening partner";
        }
        catch (Exception ex)
        {
            PlayerHint.Text = $"Playing locally; sync send failed: {ex.Message}";
        }
    }

    private void OnAudioPlaybackEnded(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            _isPlaying = false;
            UpdateSongLabels();
            UpdatePlaybackButtons();

            if (IsLiveRoom)
            {
                // Avoid both devices independently skipping at the same time.
                // Both stay paused at the end until either listener chooses Next.
                await BroadcastPlaybackStateAsync();
                PlayerHint.Text = "Track ended · choose Next to continue together";
                return;
            }

            try { await AdvanceToNextSongAsync(); }
            catch (Exception ex) { PlayerHint.Text = $"Playback finished. {ex.Message}"; }
        });
    }

    private void StartProgressTimer()
    {
        _playbackTimer ??= Dispatcher.CreateTimer();
        _playbackTimer.Interval = TimeSpan.FromMilliseconds(500);
        _playbackTimer.Tick -= OnPlaybackTimerTick;
        _playbackTimer.Tick += OnPlaybackTimerTick;
        _playbackTimer.Start();
    }

    private void OnPlaybackTimerTick(object? sender, EventArgs e)
    {
        UpdateProgressLabels();

        // Correct small clock/player drift periodically without spamming Supabase.
        if (!IsLiveRoom || !_isPlaying || _audioPlayer is null ||
            _latestSharedPlaybackPayload is not { IsPlaying: true } state ||
            DateTime.UtcNow - _lastDriftCorrectionUtc < TimeSpan.FromSeconds(8))
            return;

        _lastDriftCorrectionUtc = DateTime.UtcNow;
        double expected = state.PositionSeconds + Math.Max(0, (DateTime.UtcNow - ToUtc(state.SentAtUtc)).TotalSeconds);
        double duration = Math.Max(0, _audioPlayer.Duration);
        if (duration > 0)
            expected = Math.Clamp(expected, 0, Math.Max(0, duration - 0.25));

        double drift = expected - _audioPlayer.CurrentPosition;
        if (_audioPlayer.CanSeek && Math.Abs(drift) > 1.25)
        {
            try { _audioPlayer.Seek(expected); }
            catch { /* Keep playback going if this platform refuses a correction seek. */ }
        }
    }

    private void UpdateProgressLabels()
    {
        if (_audioPlayer is null)
        {
            FullProgressBar.Progress = 0;
            ElapsedLabel.Text = "0:00";
            DurationLabel.Text = "0:00";
            return;
        }

        double duration = Math.Max(0, _audioPlayer.Duration);
        double position = Math.Clamp(_audioPlayer.CurrentPosition, 0, Math.Max(duration, 0));
        FullProgressBar.Progress = duration > 0 ? Math.Clamp(position / duration, 0, 1) : 0;
        ElapsedLabel.Text = TimeSpan.FromSeconds(position).ToString(duration >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
        DurationLabel.Text = TimeSpan.FromSeconds(duration).ToString(duration >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
    }

    private void ReleaseAudioResources()
    {
        _playbackTimer?.Stop();
        if (_audioPlayer is not null)
        {
            _audioPlayer.PlaybackEnded -= OnAudioPlaybackEnded;
            try { _audioPlayer.Stop(); } catch { }
            try { _audioPlayer.Dispose(); } catch { }
            _audioPlayer = null;
        }
        if (_audioStream is not null)
        {
            try { _audioStream.Dispose(); } catch { }
            _audioStream = null;
        }
    }

    private async void OnBackClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("..");
    }


    private async void OnCopyRoomCodeClicked(object sender, EventArgs e)
    {
        if (!IsLiveRoom || string.IsNullOrWhiteSpace(_roomCode))
        {
            await DisplayAlert(
                "No room code",
                "Create or join a live room before copying a room code.",
                "OK");
            return;
        }

        string previousStatus = StatusLabel.Text;

        try
        {
            await Clipboard.Default.SetTextAsync(_roomCode);

            CopyRoomCodeButton.Text = "Copied!";
            StatusLabel.Text = "✓ COPIED";

            await Task.Delay(1500);

            CopyRoomCodeButton.Text = "Copy";

            if (StatusLabel.Text == "✓ COPIED")
                StatusLabel.Text = previousStatus;
        }
        catch (Exception ex)
        {
            CopyRoomCodeButton.Text = "Copy";
            await DisplayAlert(
                "Couldn't copy room code",
                ex.Message,
                "OK");
        }
    }

    // Button press/release feedback, preserving the existing visual style.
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

    // Tap reactions appear at the point where the user touches the screen.
    private void OnRootTapped(object sender, TappedEventArgs e)
    {
        if (!_isRomantic)
            return;

        Point point = e.GetPosition(RootGrid)
            ?? new Point(RootGrid.Width / 2, RootGrid.Height / 2);

        double x = Math.Clamp(point.X - 18, 0, Math.Max(0, TapEffectsLayer.Width - 36));
        double y = Math.Clamp(point.Y - 18, 0, Math.Max(0, TapEffectsLayer.Height - 36));

        string[] reactions = { "🎀", "💗", "🐱", "♡", "✨", "🐾", "💕", "🩷" };
        var reaction = new Label
        {
            Text = reactions[Random.Shared.Next(reactions.Length)],
            FontSize = 26,
            WidthRequest = 36,
            HeightRequest = 36,
            Opacity = 0,
            Scale = 0.65,
            InputTransparent = true,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };

        AbsoluteLayout.SetLayoutFlags(reaction, AbsoluteLayoutFlags.None);
        AbsoluteLayout.SetLayoutBounds(reaction, new Rect(x, y, 36, 36));
        TapEffectsLayer.Children.Add(reaction);

        _ = AnimateTapReactionAsync(reaction);
    }

    private async Task AnimateTapReactionAsync(Label reaction)
    {
        try
        {
            await reaction.FadeTo(1, 100, Easing.CubicOut);

            await Task.WhenAll(
                reaction.TranslateTo(
                    Random.Shared.Next(-14, 15), -85, 1050, Easing.CubicOut),
                reaction.ScaleTo(1.18, 220, Easing.CubicOut));

            await reaction.FadeTo(0, 300, Easing.CubicIn);
        }
        catch
        {
            // Animation interrupted by navigation.
        }
        finally
        {
            TapEffectsLayer.Children.Remove(reaction);
        }
    }

    private void StartFallingDecorations()
    {
        if (!_isRomantic || _fallCts != null)
            return;

        _fallCts = new CancellationTokenSource();
        CancellationToken token = _fallCts.Token;

        FallingLayer.Children.Clear();

        string[] stickers =
        {
            "🎀", "♡", "👗", "🪮", "☕", "🐱", "✨",
            "🩰", "🎀", "🐈", "💗", "✦", "💕", "🐾",
            "☕", "🎀", "🌸", "🐱", "👗", "✨", "♡",
            "🪮", "💕", "🩷", "🎀", "☁️", "🐈", "🌷"
        };

        double height = RootGrid.Height > 100 ? RootGrid.Height : 800;

        for (int i = 0; i < stickers.Length; i++)
        {
            var sticker = new Label
            {
                Text = stickers[i],
                FontSize = Random.Shared.Next(16, 22),
                Opacity = Random.Shared.Next(30, 50) / 100.0,
                InputTransparent = true,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center
            };

            double x = 0.05 + (i % 5) * 0.22 +
                       Random.Shared.NextDouble() * 0.025;

            AbsoluteLayout.SetLayoutFlags(
                sticker, AbsoluteLayoutFlags.PositionProportional);

            AbsoluteLayout.SetLayoutBounds(
                sticker, new Rect(x, 0, 28, 28));

            sticker.TranslationY = Random.Shared.Next(
                0, Math.Max(1, (int)(height - 25)));

            FallingLayer.Children.Add(sticker);
            _ = AnimateStickerAsync(sticker, token);
        }
    }

    private async Task AnimateStickerAsync(Label sticker, CancellationToken token)
    {
        double height = RootGrid.Height > 100 ? RootGrid.Height : 800;

        while (!token.IsCancellationRequested && _isRomantic)
        {
            try
            {
                await sticker.TranslateTo(
                    Random.Shared.Next(-18, 19),
                    height + 45,
                    (uint)Random.Shared.Next(8500, 13500),
                    Easing.Linear);

                if (token.IsCancellationRequested)
                    return;

                sticker.TranslationX = 0;
                sticker.TranslationY = -35;
                sticker.Opacity = Random.Shared.Next(30, 50) / 100.0;
            }
            catch
            {
                return;
            }
        }
    }

    private void StopFallingDecorations()
    {
        if (_fallCts != null)
        {
            _fallCts.Cancel();
            _fallCts.Dispose();
            _fallCts = null;
        }

        foreach (var item in FallingLayer.Children)
        {
            if (item is View view)
                view.CancelAnimations();
        }

        FallingLayer.Children.Clear();
        FallingLayer.IsVisible = false;
    }
}

// Lightweight repeating Romantic wallpaper; no external image files needed.
public sealed class RomanticWallpaperDrawable : IDrawable
{
    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.Alpha = 0.58f;
        canvas.StrokeColor = Color.FromArgb("#D77D9F");
        canvas.StrokeSize = 1.2f;

        int row = 0;

        for (float y = 25; y < dirtyRect.Height + 40; y += 76)
        {
            float offset = row % 2 == 0 ? 0 : 32;
            int column = 0;

            for (float x = 18 + offset; x < dirtyRect.Width + 35; x += 86)
            {
                switch ((row + column) % 7)
                {
                    case 0: DrawBow(canvas, x, y); break;
                    case 1: DrawDress(canvas, x, y); break;
                    case 2: DrawHeart(canvas, x, y); break;
                    case 3: DrawComb(canvas, x, y); break;
                    case 4: DrawCup(canvas, x, y); break;
                    case 5: DrawCat(canvas, x, y); break;
                    default: DrawSparkleAndShoe(canvas, x, y); break;
                }

                column++;
            }

            row++;
        }

        canvas.Alpha = 1f;
    }

    private static void DrawBow(ICanvas c, float x, float y)
    {
        c.DrawEllipse(x - 13, y - 7, 11, 12);
        c.DrawEllipse(x + 2, y - 7, 11, 12);
        c.DrawEllipse(x - 2, y - 3, 4, 4);
        c.DrawLine(x - 1, y + 1, x - 8, y + 10);
        c.DrawLine(x + 1, y + 1, x + 8, y + 10);
    }

    private static void DrawDress(ICanvas c, float x, float y)
    {
        c.DrawLine(x - 4, y - 12, x + 4, y - 12);
        c.DrawLine(x - 4, y - 12, x - 8, y - 5);
        c.DrawLine(x + 4, y - 12, x + 8, y - 5);
        c.DrawLine(x - 8, y - 5, x - 12, y);
        c.DrawLine(x + 8, y - 5, x + 12, y);
        c.DrawLine(x - 12, y, x - 8, y + 4);
        c.DrawLine(x + 12, y, x + 8, y + 4);
        c.DrawLine(x - 8, y + 4, x - 7, y + 12);
        c.DrawLine(x + 8, y + 4, x + 7, y + 12);
        c.DrawLine(x - 7, y + 12, x + 7, y + 12);
        c.DrawLine(x - 4, y - 12, x, y - 8);
        c.DrawLine(x + 4, y - 12, x, y - 8);
    }

    private static void DrawHeart(ICanvas c, float x, float y)
    {
        c.DrawEllipse(x - 10, y - 8, 10, 10);
        c.DrawEllipse(x, y - 8, 10, 10);
        c.DrawLine(x - 10, y - 1, x, y + 11);
        c.DrawLine(x + 10, y - 1, x, y + 11);
    }

    private static void DrawComb(ICanvas c, float x, float y)
    {
        c.DrawRoundedRectangle(x - 12, y - 2, 24, 7, 2);

        for (int i = -9; i <= 9; i += 4)
            c.DrawLine(x + i, y + 5, x + i, y + 10);
    }

    private static void DrawCup(ICanvas c, float x, float y)
    {
        c.DrawRoundedRectangle(x - 9, y - 4, 15, 14, 2);
        c.DrawEllipse(x + 4, y - 2, 7, 8);
        c.DrawLine(x - 9, y + 12, x + 8, y + 12);
        c.DrawLine(x - 4, y - 8, x - 5, y - 11);
        c.DrawLine(x + 1, y - 8, x, y - 12);
    }

    private static void DrawCat(ICanvas c, float x, float y)
    {
        c.DrawLine(x - 10, y - 4, x - 11, y - 14);
        c.DrawLine(x - 11, y - 14, x - 3, y - 9);
        c.DrawLine(x + 3, y - 9, x + 11, y - 14);
        c.DrawLine(x + 11, y - 14, x + 10, y - 4);
        c.DrawEllipse(x - 10, y - 8, 20, 20);
        c.DrawEllipse(x - 5, y, 2, 2);
        c.DrawEllipse(x + 3, y, 2, 2);
        c.DrawLine(x - 2, y + 5, x + 2, y + 5);
        c.DrawLine(x - 8, y + 4, x - 13, y + 2);
        c.DrawLine(x + 8, y + 4, x + 13, y + 2);
    }

    private static void DrawSparkleAndShoe(ICanvas c, float x, float y)
    {
        c.DrawLine(x, y - 13, x, y + 13);
        c.DrawLine(x - 10, y, x + 10, y);
        c.DrawLine(x - 6, y - 8, x + 6, y + 8);
        c.DrawLine(x + 6, y - 8, x - 6, y + 8);
        c.DrawLine(x - 13, y + 17, x - 2, y + 17);
        c.DrawLine(x - 13, y + 17, x - 10, y + 12);
        c.DrawLine(x - 10, y + 12, x - 4, y + 13);
        c.DrawLine(x - 4, y + 13, x + 1, y + 17);
        c.DrawLine(x + 1, y + 17, x - 1, y + 20);
        c.DrawLine(x - 1, y + 20, x - 13, y + 17);
    }
}
