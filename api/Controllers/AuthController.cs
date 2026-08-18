using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UpJira.Api.Data;
using UpJira.Api.Entities;
using UpJira.Api.Services;

namespace UpJira.Api.Controllers;

public record RegisterRequest(string Email, string Password, string Name);
public record LoginRequest(string Email, string Password);

[ApiController]
[Route("api/auth")]
public class AuthController(UpJiraDbContext db, JwtService jwt) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return BadRequest(new { error = "Email inválido." });
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            return BadRequest(new { error = "La contraseña tiene que tener al menos 8 caracteres." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { error = "Falta el nombre." });

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            return Conflict(new { error = "Ya existe una cuenta con ese email." });

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            Name = request.Name.Trim(),
            PasswordHash = PasswordHasher.Hash(request.Password),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        return Ok(new { token = jwt.IssueToken(user) });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

        if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
            return Unauthorized(new { error = "Email o contraseña incorrectos." });

        return Ok(new { token = jwt.IssueToken(user) });
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await db.Users.Include(u => u.JiraConnection).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound();

        return Ok(new
        {
            user.Id,
            user.Email,
            user.Name,
            Jira = user.JiraConnection is null ? null : new
            {
                user.JiraConnection.SiteUrl,
                user.JiraConnection.JiraEmail,
            },
        });
    }
}
