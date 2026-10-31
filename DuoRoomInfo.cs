namespace DuoParty;

public sealed class DuoRoomInfo
{
    public string RoomId { get; set; } = string.Empty;

    public string RoomCode { get; set; } = string.Empty;

    // Alternative property names for compatibility.
    public string Id => RoomId;

    public string Code => RoomCode;

    // Allows a (RoomId, RoomCode) tuple from SupabaseService
    // to be assigned to a DuoRoomInfo variable.
    public static implicit operator DuoRoomInfo(
        (string RoomId, string RoomCode) room)
    {
        return new DuoRoomInfo
        {
            RoomId = room.RoomId,
            RoomCode = room.RoomCode
        };
    }
}