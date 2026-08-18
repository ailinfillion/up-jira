namespace UpJira.Api.Entities;

public enum ChatRole
{
    User,
    Assistant
}

public class ChatMessage
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid ChatSessionId { get; set; }
    public ChatSession? ChatSession { get; set; }
    public ChatRole Role { get; set; }
    public required string Content { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
