using System.Data.Common;
using Himgiri.Core.Interfaces.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Himgiri.Infrastructure.Data;

/// <summary>
/// Propagates the active tenant into PostgreSQL GUCs (app.current_org_id / app.platform_bypass)
/// so PostgreSQL Row-Level Security policies enforce isolation behind EF Core query filters.
///
/// NOTE: On Supabase/PgBouncer **transaction pooling** (port 6543), only transaction-local
/// set_config(..., true) inside an explicit transaction is guaranteed leak-free across pooled
/// connections. Before enabling Migration M5 (RLS) on non-transactional autocommit queries,
/// either use session pooling (port 5432) or wrap request reads in a transaction.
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
