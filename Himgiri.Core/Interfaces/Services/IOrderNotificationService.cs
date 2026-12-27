using System;
using System.Threading;
using System.Threading.Tasks;
using Himgiri.Core.Models;

namespace Himgiri.Core.Interfaces.Services;

public interface IOrderNotificationService
{
    Task<JsonModel<bool>> SendOrderConfirmationAsync(Guid orderId, Guid organizationId, CancellationToken ct = default);
    Task<JsonModel<bool>> SendOrderDispatchedAsync(Guid orderId, Guid organizationId, CancellationToken ct = default);
    Task<JsonModel<bool>> SendOrderCancelledAsync(Guid orderId, Guid organizationId, string reason, CancellationToken ct = default);
}
