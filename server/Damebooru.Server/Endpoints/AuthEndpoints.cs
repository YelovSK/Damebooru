using System.Security.Claims;
using Damebooru.Core.Config;
using Damebooru.Core.DTOs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace Damebooru.Server.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/auth");

        group.MapPost("/login", async (LoginRequestDto request, HttpContext httpContext, IOptions<DamebooruConfig> config) =>
        {
            var auth = config.Value.Auth;
            if (!auth.Enabled)
            {
                return Results.BadRequest("Authentication is disabled.");
            }

            if (!string.Equals(request.Username, auth.Username, StringComparison.Ordinal)
                || !string.Equals(request.Password, auth.Password, StringComparison.Ordinal))
            {
                return Results.Unauthorized();
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, auth.Username),
                new(ClaimTypes.Name, auth.Username)
            };

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal,
                new AuthenticationProperties
                {
                    IsPersistent = true,
                    AllowRefresh = true,
                    ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30)
                });

            return Results.Ok(new AuthSessionDto
            {
                Username = auth.Username,
                IsAuthenticated = true,
                AuthEnabled = true
            });
        })
        .AllowAnonymous()
        .RequireRateLimiting("auth-login");

        group.MapPost("/logout", async (HttpContext httpContext, IOptions<DamebooruConfig> config) =>
        {
            if (config.Value.Auth.Enabled)
            {
                await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }

            return Results.NoContent();
        });

        group.MapGet("/me", (ClaimsPrincipal user, IOptions<DamebooruConfig> config) =>
        {
            var auth = config.Value.Auth;
            if (!auth.Enabled)
            {
                return Results.Ok(new AuthSessionDto
                {
                    Username = string.IsNullOrWhiteSpace(auth.Username) ? "local" : auth.Username,
                    IsAuthenticated = true,
                    AuthEnabled = false
                });
            }

            if (!(user.Identity?.IsAuthenticated ?? false))
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new AuthSessionDto
            {
                Username = user.Identity?.Name ?? "user",
                IsAuthenticated = true,
                AuthEnabled = true
            });
        })
        .AllowAnonymous();

        return group;
    }
}
