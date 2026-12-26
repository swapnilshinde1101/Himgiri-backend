using System.Data.Common;
using Himgiri.Core.Interfaces.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Himgiri.Infrastructure.Data;

/// <summary>
/// Propagates the active tenant into PostgreSQL transaction-local GUCs
/// (app.current_org_id / app.platform_bypass) so PostgreSQL Row-Level Security
/// policies enforce isolation as defense-in-depth behind EF Core query filters.
/// Uses is_local = true so pooled PgBouncer/Supabase connections never leak context.
/// </summary>
public sealed class TenantConnectionInterceptor : DbTransactionInterceptor
{
    private readonly ITenantContext _tenantContext;

    public TenantConnectionInterceptor(ITenantContext tenantContext)
    {
        _tenantContext = tenantContext;
    }

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        ApplyTenantSettings(connection, result);
        return base.TransactionStarted(connection, eventData, result);
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        await ApplyTenantSettingsAsync(connection, result, cancellationToken);
        return await base.TransactionStartedAsync(connection, eventData, result, cancellationToken);
    }

    private void ApplyTenantSettings(DbConnection connection, DbTransaction transaction)
    {
        if (connection is not NpgsqlConnection) return;

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT set_config('app.current_org_id', @orgId, true), set_config('app.platform_bypass', @bypass, true);";
        AddParameters(cmd);
        cmd.ExecuteNonQuery();
    }

    private async Task ApplyTenantSettingsAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct)
    {
        if (connection is not NpgsqlConnection) return;

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT set_config('app.current_org_id', @orgId, true), set_config('app.platform_bypass', @bypass, true);";
        AddParameters(cmd);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private void AddParameters(DbCommand cmd)
    {
        var orgParam = cmd.CreateParameter();
        orgParam.ParameterName = "@orgId";
        orgParam.Value = _tenantContext.IsResolved ? _tenantContext.OrganizationId.ToString() : string.Empty;
        cmd.Parameters.Add(orgParam);

        var bypassParam = cmd.CreateParameter();
        bypassParam.ParameterName = "@bypass";
        bypassParam.Value = _tenantContext.IsPlatformBypass ? "true" : "false";
        cmd.Parameters.Add(bypassParam);
    }
}
