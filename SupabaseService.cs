using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Supabase;
using Supabase.Postgrest;
using Supabase.Realtime;
using Supabase.Realtime.PostgresChanges;

using static Supabase.Postgrest.Constants;

using SupabaseClient = Supabase.Client;

namespace DuoParty;

public static class SupabaseService
{
    // =======================================================
    // SUPABASE CONFIGURATION
    // =======================================================

    private const string SupabaseUrl =
        "https://pxvaaxskbkmiabfmyltp.supabase.co";

    private const string SupabaseKey =
        "sb_publishable_aiyoITFPYbQjwmKyMBDDmg_4hFwQ-Vb";

    private static SupabaseClient? _client;

    private static Guid _userId;

    private static RealtimeChannel? _messagesChannel;

    private static readonly SemaphoreSlim ConnectionLock = new(1, 1);

    // Used by CommandRoomPage to identify the current user.
    public static string CurrentUserId =>
        _userId == Guid.Empty ? string.Empty : _userId.ToString();


    // =======================================================
    // CONNECT AND SIGN IN
    // =======================================================

    public static async Task ConnectAndSignInAsync()
    {
        await ConnectionLock.WaitAsync();

        try
        {
            if (_client == null)
            {
                var client = new SupabaseClient(
                    SupabaseUrl,
                    SupabaseKey,
                    new SupabaseOptions
                    {
                        AutoRefreshToken = true,
                        AutoConnectRealtime = true
                    });

                await client.InitializeAsync();

                _client = client;
            }

            SupabaseClient supabaseClient = _client;

            if (supabaseClient.Auth.CurrentSession == null)
            {
                await supabaseClient.Auth.SignInAnonymously();
            }

            string? userId =
                supabaseClient.Auth.CurrentUser?.Id;

            if (string.IsNullOrWhiteSpace(userId) ||
                !Guid.TryParse(userId, out Guid parsedUserId))
            {
                throw new InvalidOperationException(
                    "Supabase sign-in did not return a valid user ID.");
            }

            _userId = parsedUserId;
        }
        finally
        {
            ConnectionLock.Release();
        }
    }


    // =======================================================
    // CREATE A DUO ROOM
    // =======================================================

    public static async Task<(string RoomId, string RoomCode)>
        CreateDuoRoomAsync(string displayName = "Listener")
    {
        await ConnectAndSignInAsync();

        SupabaseClient client = _client
            ?? throw new InvalidOperationException(
                "Supabase is not connected.");

        var parameters = new Dictionary<string, object>
        {
            ["p_display_name"] = displayName
        };

        var response = await client.Rpc(
            "create_duo_room",
            parameters);

        return ParseRoomResponse(response.Content);
    }


    // =======================================================
    // JOIN A DUO ROOM
    // =======================================================

    public static async Task<(string RoomId, string RoomCode)>
        JoinDuoRoomAsync(
            string roomCode,
            string displayName = "Listener")
    {
        await ConnectAndSignInAsync();

        SupabaseClient client = _client
            ?? throw new InvalidOperationException(
                "Supabase is not connected.");

        if (string.IsNullOrWhiteSpace(roomCode))
        {
            throw new ArgumentException(
                "Please enter a room code.",
                nameof(roomCode));
        }

        var parameters = new Dictionary<string, object>
        {
            ["p_code"] = roomCode.Trim().ToUpperInvariant(),
            ["p_display_name"] = displayName
        };

        var response = await client.Rpc(
            "join_duo_room",
            parameters);

        return ParseRoomResponse(response.Content);
    }


    // =======================================================
    // READ THE ROOM DETAILS RETURNED BY THE RPC
    // =======================================================

    private static (string RoomId, string RoomCode)
        ParseRoomResponse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException(
                "Supabase returned an empty room response.");
        }

        using JsonDocument document = JsonDocument.Parse(json);

        JsonElement room = document.RootElement;

        if (room.ValueKind == JsonValueKind.Array)
        {
            if (room.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "Supabase did not return room details.");
            }

            room = room[0];
        }

        string? roomId = ReadJsonValue(
            room, "room_id", "roomId", "id");

        string? roomCode = ReadJsonValue(
            room, "room_code", "roomCode", "code");

        if (string.IsNullOrWhiteSpace(roomId) ||
            string.IsNullOrWhiteSpace(roomCode))
        {
            throw new InvalidOperationException(
                "Room ID or room code is missing from the Supabase response.");
        }

        if (!Guid.TryParse(roomId, out _))
        {
            throw new InvalidOperationException(
                "Supabase returned an invalid room ID.");
        }

        return (roomId, roomCode);
    }


    private static string? ReadJsonValue(
        JsonElement element,
        params string[] possibleNames)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            foreach (string name in possibleNames)
            {
                string actual =
                    property.Name.Replace("_", "");

                string expected =
                    name.Replace("_", "");

                if (string.Equals(
                    actual,
                    expected,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.ValueKind ==
                           JsonValueKind.String
                        ? property.Value.GetString()
                        : property.Value.ToString();
                }
            }
        }

        return null;
    }


    // =======================================================
    // LOAD CHAT HISTORY
    // =======================================================

    public static async Task<List<ChatMessageRecord>>
        LoadRecentMessagesAsync(string roomId)
    {
        await ConnectAndSignInAsync();

        SupabaseClient client = _client
            ?? throw new InvalidOperationException(
                "Supabase is not connected.");

        if (!Guid.TryParse(roomId, out Guid roomGuid))
        {
            throw new ArgumentException(
                "The room ID is invalid.",
                nameof(roomId));
        }

        var response = await client
            .From<ChatMessageRecord>()
            .Filter(
                "room_id",
                Operator.Equals,
                roomGuid.ToString())
            .Order(
                message => message.CreatedAt,
                Ordering.Ascending)
            .Limit(100)
            .Get();

        return response.Models;
    }


    // =======================================================
    // SEND A CHAT MESSAGE
    // =======================================================

    public static async Task<ChatMessageRecord>
        SendMessageAsync(string roomId, string body)
    {
        await ConnectAndSignInAsync();

        SupabaseClient client = _client
            ?? throw new InvalidOperationException(
                "Supabase is not connected.");

        if (!Guid.TryParse(roomId, out Guid roomGuid))
        {
            throw new ArgumentException(
                "The room ID is invalid.",
                nameof(roomId));
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException(
                "A message cannot be empty.",
                nameof(body));
        }

        var message = new ChatMessageRecord
        {
            Id = Guid.NewGuid(),
            RoomId = roomGuid,
            SenderId = _userId,
            Body = body.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        await client
            .From<ChatMessageRecord>()
            .Insert(message);

        return message;
    }


    // =======================================================
    // SUBSCRIBE TO LIVE ROOM MESSAGES
    // =======================================================

    public static async Task SubscribeToRoomMessagesAsync(
        string roomId,
        Action<ChatMessageRecord> onMessage)
    {
        await ConnectAndSignInAsync();

        SupabaseClient client = _client
            ?? throw new InvalidOperationException(
                "Supabase is not connected.");

        if (!Guid.TryParse(roomId, out Guid roomGuid))
        {
            throw new ArgumentException(
                "The room ID is invalid.",
                nameof(roomId));
        }

        if (onMessage == null)
        {
            throw new ArgumentNullException(nameof(onMessage));
        }

        StopMessageSubscription();

        RealtimeChannel channel =
            client.Realtime.Channel($"room-messages-{roomGuid}");

        channel.Register(
            new PostgresChangesOptions(
                "public",
                "messages",
                PostgresChangesOptions.ListenType.Inserts,
                $"room_id=eq.{roomGuid}"));

        channel.AddPostgresChangeHandler(
            PostgresChangesOptions.ListenType.Inserts,
            (_, change) =>
            {
                try
                {
                    ChatMessageRecord? message =
                        change.Model<ChatMessageRecord>();

                    if (message != null &&
                        message.RoomId == roomGuid)
                    {
                        onMessage(message);
                    }
                }
                catch
                {
                    // Ignore an invalid individual realtime event.
                }
            });

        await channel.Subscribe();

        _messagesChannel = channel;
    }


    // =======================================================
    // STOP THE CURRENT REALTIME SUBSCRIPTION
    // =======================================================

    public static void StopMessageSubscription()
    {
        RealtimeChannel? channel = _messagesChannel;

        _messagesChannel = null;

        if (channel == null || _client == null)
        {
            return;
        }

        try
        {
            _client.Realtime.Remove(channel);
        }
        catch
        {
            // The channel might already be disconnected.
        }
    }
}