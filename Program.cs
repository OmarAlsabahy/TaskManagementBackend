using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using TaskManagementApi.Data;
using TaskManagementApi.Models;
using TaskManagementApi.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseInMemoryDatabase("TaskDb"));

builder.Services.AddSingleton<JwtService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = false,
        ValidateAudience = false,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey =
            new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(JwtService.SecretKey))
    };
});

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    db.Users.Add(new User
    {
        Id = 1,
        Username = "admin",
        Password = "123456",
        Email = "admin@example.com"
    });

    db.SaveChanges();
}

#region Authentication

app.MapPost("/login",
async (
LoginRequest request,
AppDbContext db,
JwtService jwt)=>
{
    var user = await db.Users.FirstOrDefaultAsync(x =>
        x.Username == request.Username &&
        x.Password == request.Password);

    if (user is null)
        return Results.Unauthorized();

    var accessToken = jwt.GenerateAccessToken(user);

    var refreshToken = jwt.GenerateRefreshToken();

    db.RefreshTokens.Add(new RefreshToken
    {
        Token = refreshToken,
        UserId = user.Id,
        Expiration =
            DateTime.UtcNow.AddDays(7)
    });

    await db.SaveChangesAsync();

    return Results.Ok(new
    {
        accessToken,
        refreshToken
    });
});

app.MapPost("/refresh",
async (
RefreshRequest request,
AppDbContext db,
JwtService jwt)=>
{
    var stored = await db.RefreshTokens
        .FirstOrDefaultAsync(x =>
            x.Token == request.RefreshToken);

    if (stored == null ||
        stored.Expiration < DateTime.UtcNow)
        return Results.Unauthorized();

    var user = await db.Users.FindAsync(stored.UserId);

    var access = jwt.GenerateAccessToken(user!);

    return Results.Ok(new
    {
        accessToken = access
    });
});

app.MapGet("/profile",
async (
ClaimsPrincipal currentUser,
AppDbContext db) =>
{
    var userIdClaim = currentUser.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    if (userIdClaim is null || !int.TryParse(userIdClaim, out var userId))
        return Results.Unauthorized();

    var user = await db.Users.FindAsync(userId);

    if (user is null)
        return Results.NotFound(new { message = "User not found." });

    return Results.Ok(new
    {
        user.Id,
        user.Username,
        user.Email
    });
})
.RequireAuthorization();

#endregion

#region Tasks

app.MapGet("/tasks",
async (AppDbContext db)=>
await db.Tasks.ToListAsync())
.RequireAuthorization();

app.MapGet("/projects",
async (AppDbContext db)=>
await db.Projects.Include(p => p.Tasks).ToListAsync())
.RequireAuthorization();

app.MapGet("/tasks/{id}",
async (int id, AppDbContext db)=>
{
    var task = await db.Tasks.FindAsync(id);

    return task is null
        ? Results.NotFound()
        : Results.Ok(task);
})
.RequireAuthorization();

app.MapGet("/projects/{id}",
async (int id, AppDbContext db)=>
{
    var projects = await db.Projects.Include(p => p.Tasks).FirstOrDefaultAsync(p => p.Id == id);

    return projects is null
        ? Results.NotFound()
        : Results.Ok(projects);
})
.RequireAuthorization();

app.MapPost("/tasks",
async (TaskItem task, AppDbContext db)=>
{
    task.Id = db.Tasks.Count() + 1;
    db.Tasks.Add(task);

    await db.SaveChangesAsync();

    return Results.Created($"/tasks/{task.Id}", task);
})
.RequireAuthorization();

app.MapPost("/projects",
async (Project project, AppDbContext db)=>
{
    project.Id = db.Projects.Count() + 1;
    db.Projects.Add(project);

    await db.SaveChangesAsync();

    return Results.Created($"/projects/{project.Id}", project);
})
.RequireAuthorization();

app.MapPut("/tasks/{id}",
async (
int id,
TaskItem input,
AppDbContext db)=>
{
    var task = await db.Tasks.FindAsync(id);

    if (task is null)
        return Results.NotFound();
    if (!string.IsNullOrEmpty(input.Title))
    {
        task.Title = input.Title;
    }
    if (!string.IsNullOrEmpty(input.Description))
    {
        task.Description = input.Description;
    }
    if (task.Priority != input.Priority)
    {
        task.Priority = input.Priority;
    }
    if (task.Completed != input.Completed)
    {
        task.Completed = input.Completed;
    }

    await db.SaveChangesAsync();

    return Results.NoContent();
})
.RequireAuthorization();
app.MapPut("/projects/{id}",
async (
int id,
Project input,
AppDbContext db)=>
{
    var project = await db.Projects
        .Include(p => p.Tasks)
        .FirstOrDefaultAsync(p => p.Id == id);

    if (project is null)
        return Results.NotFound();

    if (!string.IsNullOrEmpty(input.Name))
    {
        project.Name = input.Name;
    }

    if (!string.IsNullOrEmpty(input.Description))
    {
        project.Description = input.Description;
    }

    if (input.Tasks != null)
    {
        project.Tasks = input.Tasks;
    }

    await db.SaveChangesAsync();

    return Results.Ok(project);
})
.RequireAuthorization();

#endregion

app.Run();

public record LoginRequest(string Username,string Password);

public record RefreshRequest(string RefreshToken);
