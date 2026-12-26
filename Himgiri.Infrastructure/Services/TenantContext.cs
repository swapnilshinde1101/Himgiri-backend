using Himgiri.Core.Interfaces.Services;

namespace Himgiri.Infrastructure.Services;

/// <summary>
/// Scoped tenant holder with nested-scope support. Defaults to unresolved (Guid.Empty,
/// IsPlatformBypass = false) so EF Core global query filters fail closed.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private readonly Stack<(Guid OrgId, string? Slug, bool IsResolved, bool IsBypass)> _scopes = new();

    public Guid OrganizationId { get; private set; } = Guid.Empty;
    public string? OrganizationSlug { get; private set; }
    public bool IsResolved { get; private set; } = false;
    public bool IsPlatformBypass { get; private set; } = false;

    public IDisposable BeginScope(Guid organizationId, string? organizationSlug = null)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId cannot be empty when opening a tenant scope.", nameof(organizationId));

        PushCurrentState();
        OrganizationId = organizationId;
        OrganizationSlug = organizationSlug;
        IsResolved = true;
        IsPlatformBypass = false;
        return new ScopeHandle(this);
    }

    public IDisposable BeginPlatformScope()
    {
        PushCurrentState();
        OrganizationId = Guid.Empty;
        OrganizationSlug = null;
        IsResolved = false;
        IsPlatformBypass = true;
        return new ScopeHandle(this);
    }

    private void PushCurrentState()
    {
        _scopes.Push((OrganizationId, OrganizationSlug, IsResolved, IsPlatformBypass));
    }

    private void PopState()
    {
        if (_scopes.Count > 0)
        {
            var prev = _scopes.Pop();
            OrganizationId = prev.OrgId;
            OrganizationSlug = prev.Slug;
            IsResolved = prev.IsResolved;
            IsPlatformBypass = prev.IsBypass;
        }
        else
        {
            OrganizationId = Guid.Empty;
            OrganizationSlug = null;
            IsResolved = false;
            IsPlatformBypass = false;
        }
    }

    private sealed class ScopeHandle(TenantContext owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner.PopState();
        }
    }
}
