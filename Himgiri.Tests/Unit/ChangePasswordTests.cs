using Himgiri.Core.DTOs;
using Himgiri.Core.Entities;
using Himgiri.Core.Enums;
using Himgiri.Infrastructure.Data;
using Himgiri.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Himgiri.Tests.Unit;

public class ChangePasswordTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly HimgiriDbContext _db;
    private readonly IDisposable _platformScope;
    private readonly AuthService _auth;
    private readonly AdminUser _user;

    public ChangePasswordTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<HimgiriDbContext>()
            .UseSqlite(_connection)
            .Options;

        var tenantContext = new TenantContext();
        _platformScope = tenantContext.BeginPlatformScope();

        _db = new HimgiriDbContext(options, tenantContext);
        _db.Database.EnsureCreated();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "unit-test-secret-key-at-least-32-chars-long!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience"
            })
            .Build();

        _auth = new AuthService(_db, config);

        _user = new AdminUser
        {
            Id = Guid.NewGuid(),
            Name = "Operator Test",
            Email = "operator@test.local",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass@123", workFactor: 4),
            Role = AdminRole.SuperAdmin,
            IsPlatformSuperAdmin = true,
            IsActive = true,
            PermissionVersion = 1
        };
        _db.AdminUsers.Add(_user);
        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = _user.Id,
            TokenHash = "ACTIVE_RT_HASH",
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _platformScope.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task ChangePasswordAsync_WrongCurrentPassword_Returns400AndKeepsOldHash()
    {
        var originalHash = _user.PasswordHash;
        var res = await _auth.ChangePasswordAsync(_user.Id, new ChangePasswordRequest("WrongPass@1", "NewStrong@123"));

        Assert.Equal(400, res.StatusCode);
        var reloaded = await _db.AdminUsers.FindAsync(_user.Id);
        Assert.Equal(originalHash, reloaded!.PasswordHash);
        Assert.Equal(1, reloaded.PermissionVersion);
    }

    [Fact]
    public async Task ChangePasswordAsync_SamePassword_Returns400()
    {
        var res = await _auth.ChangePasswordAsync(_user.Id, new ChangePasswordRequest("OldPass@123", "OldPass@123"));
        Assert.Equal(400, res.StatusCode);
    }

    [Fact]
    public async Task ChangePasswordAsync_ValidChange_UpdatesHashBumpsVersionAndRevokesTokens()
    {
        var res = await _auth.ChangePasswordAsync(_user.Id, new ChangePasswordRequest("OldPass@123", "NewStrong@123"));

        Assert.Equal(200, res.StatusCode);

        var reloaded = await _db.AdminUsers.FindAsync(_user.Id);
        Assert.True(BCrypt.Net.BCrypt.Verify("NewStrong@123", reloaded!.PasswordHash));
        Assert.Equal(2, reloaded.PermissionVersion);

        var rt = await _db.RefreshTokens.SingleAsync(r => r.UserId == _user.Id);
        Assert.NotNull(rt.RevokedAt);
    }
}
