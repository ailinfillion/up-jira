namespace UpJira.Api.Entities;

public class ChatSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<ChatMessage> Messages { get; set; } = [];
}
