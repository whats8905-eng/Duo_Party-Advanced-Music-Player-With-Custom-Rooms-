
using System;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;

namespace DuoParty;

[Table("messages")]
public class ChatMessageRecord : BaseModel
{
    [PrimaryKey("id")]
    public Guid Id { get; set; }

    [Column("room_id")]
    public Guid RoomId { get; set; }

    [Column("sender_id")]
    public Guid SenderId { get; set; }

    [Column("body")]
    public string Body { get; set; } = "";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; }
}
