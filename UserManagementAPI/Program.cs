using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

var builder = WebApplication.CreateBuilder(args);

// přidáme logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var app = builder.Build();


// ----------------------------
// In-memory "databáze" users
// ----------------------------
var users = new Dictionary<int, User>
{
    { 1, new User { Id = 1, Name = "Alice", Email = "alice@example.com" } },
    { 2, new User { Id = 2, Name = "Bob",   Email = "bob@example.com" } }
};

// jednoduchá validace modelu User
bool IsValidUser(User user, out string error)
{
    if (string.IsNullOrWhiteSpace(user.Name))
    {
        error = "User name cannot be empty.";
        return false;
    }

    if (string.IsNullOrWhiteSpace(user.Email) ||
        !Regex.IsMatch(user.Email, @"^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$"))
    {
        error = "Invalid email address.";
        return false;
    }

    error = string.Empty;
    return true;
}


// ======================================================================
//  MIDDLEWARE DEFINICE
// ======================================================================

// 1) Error-handling middleware
//    - chytá neodchycené výjimky
//    - vrací konzistentní JSON: { "error": "Internal server error." }
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("GlobalExceptionMiddleware");

        logger.LogError(ex, "Unhandled exception");

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        var errorPayload = new { error = "Internal server error." };
        var json = JsonSerializer.Serialize(errorPayload);

        await context.Response.WriteAsync(json);
    }
});


// 2) Authentication middleware
//    - očekává header Authorization: Bearer SECRET_TOKEN
//    - když není nebo je špatně, vrátí 401 Unauthorized
//    - K endpointům můžeme případně pustit anonym jen na některé path (např. GET /health)
app.Use(async (context, next) =>
{
    // povolíme např. volně healthcheck
    if (context.Request.Path.StartsWithSegments("/health"))
    {
        await next();
        return;
    }

    // pro ostatní: zkontroluj token
    if (!context.Request.Headers.TryGetValue("Authorization", out var authHeader))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsync("Unauthorized: Missing token.");
        return;
    }

    // very simple token check (hardcoded demo)
    // např.: Authorization: Bearer mysecrettoken
    var expected = "Bearer mysecrettoken";

    if (!string.Equals(authHeader.ToString(), expected, System.StringComparison.Ordinal))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsync("Unauthorized: Invalid token.");
        return;
    }

    // authenticated -> pokračuj dál
    await next();
});


// 3) Logging middleware
//    - loguje HTTP method, path a status code
app.Use(async (context, next) =>
{
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
        .CreateLogger("RequestLoggingMiddleware");

    var method = context.Request.Method;
    var path = context.Request.Path;

    await next(); // nech request doběhnout, ať máme status code

    var statusCode = context.Response.StatusCode;

    logger.LogInformation("HTTP {Method} {Path} responded {StatusCode}",
        method, path, statusCode);
});


// ======================================================================
//  ENDPOINTY (minimal API)
// ======================================================================

// healthcheck (bez auth kvůli výjimce v auth middleware)
app.MapGet("/health", () => Results.Ok(new { status = "OK" }));

// GET /users – optimalizované vrácení read-only seznamu
app.MapGet("/users", () =>
{
    var result = users.Values.ToList().AsReadOnly();
    return Results.Ok(result);
});

// GET /users/{id}
app.MapGet("/users/{id:int}", (int id) =>
{
    if (users.TryGetValue(id, out var user))
    {
        return Results.Ok(user);
    }

    return Results.NotFound(new { error = $"User with ID {id} not found." });
});

// POST /users
app.MapPost("/users", (User newUser) =>
{
    if (!IsValidUser(newUser, out var validationError))
    {
        return Results.BadRequest(new { error = validationError });
    }

    int newId = users.Count == 0 ? 1 : users.Keys.Max() + 1;
    newUser.Id = newId;
    users[newId] = newUser;

    return Results.Created($"/users/{newId}", newUser);
});

// PUT /users/{id}
app.MapPut("/users/{id:int}", (int id, User updatedUser) =>
{
    if (!users.ContainsKey(id))
    {
        return Results.NotFound(new { error = $"User with ID {id} not found." });
    }

    if (!IsValidUser(updatedUser, out var validationError))
    {
        return Results.BadRequest(new { error = validationError });
    }

    updatedUser.Id = id;
    users[id] = updatedUser;

    return Results.Ok(updatedUser);
});

// DELETE /users/{id}
app.MapDelete("/users/{id:int}", (int id) =>
{
    if (users.Remove(id))
    {
        return Results.NoContent();
    }

    return Results.NotFound(new { error = $"User with ID {id} not found." });
});


app.Run();


// ======================================================================
//  MODEL
// ======================================================================
public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = default!;
    public string Email { get; set; } = default!;
}
