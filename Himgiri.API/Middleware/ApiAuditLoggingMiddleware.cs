using System.Text;
using System.Text.RegularExpressions;
using Himgiri.API.Extensions;
using Himgiri.Core.Entities;
using Himgiri.Core.Interfaces.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Himgiri.API.Middleware;

public partial class ApiAuditLoggingMiddleware
{
    public const int MaxLoggedBodyLength = 16_384;

    private readonly RequestDelegate _next;
    private readonly IServiceScopeFactory _scopeFactory;

    public ApiAuditLoggingMiddleware(RequestDelegate next, IServiceScopeFactory scopeFactory)
    {
        _next = next;
        _scopeFactory = scopeFactory;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var shouldBufferRequest = ShouldBufferBody(context.Request.ContentType);
        string? requestBody = null;

        if (shouldBufferRequest)
        {
            context.Request.EnableBuffering();
            requestBody = await ReadBoundedStreamAsync(context.Request.Body, MaxLoggedBodyLength);
            context.Request.Body.Position = 0;
        }
        else if (context.Request.ContentLength > 0)
        {
            requestBody = $"[omitted content-type: {context.Request.ContentType}]";
        }

        // Capture response body for error logging without replacing stream unnecessarily on binary responses later
        var originalResponseBodyStream = context.Response.Body;
        using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        try
        {
            await _next(context);

            if (context.Response.StatusCode >= 400)
            {
                var responseText = ShouldBufferBody(context.Response.ContentType)
                    ? await ReadBoundedStreamAsync(responseBody, MaxLoggedBodyLength)
                    : $"[omitted content-type: {context.Response.ContentType}]";
                await SaveLogInIsolatedScope(context, requestBody, responseText);
            }
        }
        catch (Exception ex)
        {
            await SaveLogInIsolatedScope(context, requestBody, null, ex);
            throw; // Re-throw for ExceptionMiddleware to handle
        }
        finally
        {
            responseBody.Position = 0;
            await responseBody.CopyToAsync(originalResponseBodyStream);
            context.Response.Body = originalResponseBodyStream;
        }
    }

    private async Task SaveLogInIsolatedScope(HttpContext context, string? requestBody, string? responseText, Exception? ex = null)
    {
        try
        {
            if (context.Request.Path.StartsWithSegments("/swagger"))
                return;

            using var scope = _scopeFactory.CreateScope();
            var logRepo = scope.ServiceProvider.GetRequiredService<IApiErrorLogRepository>();

            var orgId = ResolveOrganizationId(context);
            var safeQuery = MaskQuerySecrets(context.Request.QueryString.ToString());

            var log = new ApiErrorLog
            {
                OrganizationId = orgId,
                RequestType = context.Request.Method,
                Url = context.Request.Path + safeQuery,
                QueryParams = safeQuery,
                IpAddress = context.Connection.RemoteIpAddress?.ToString(),
                UserAgent = context.Request.Headers["User-Agent"].FirstOrDefault(),
                ResponseCode = context.Response.StatusCode,
                Payload = MaskSensitiveData(requestBody),
                Response = MaskSensitiveData(responseText),
                UserId = context.User.GetUserId() != Guid.Empty ? context.User.GetUserId() : null,
                UserEmail = context.User.GetUserEmail(),
                ExceptionMessage = ex?.Message,
                StackTrace = ex?.StackTrace
            };

            await logRepo.AddAsync(log);
        }
        catch
        {
            // Suppress logging write errors to ensure client response pipeline is never broken
        }
    }

    private static Guid? ResolveOrganizationId(HttpContext context)
    {
        if (context.Items.TryGetValue("OrganizationId", out var itemVal))
        {
            if (itemVal is Guid guid && guid != Guid.Empty) return guid;
            if (Guid.TryParse(itemVal?.ToString(), out var parsed) && parsed != Guid.Empty) return parsed;
        }

        var orgClaim = context.User.FindFirst("org_id")?.Value;
        return Guid.TryParse(orgClaim, out var claimOrgId) && claimOrgId != Guid.Empty ? claimOrgId : null;
    }

    private static bool ShouldBufferBody(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return true;
        if (contentType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase)) return false;
        if (contentType.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase)) return false;
        if (contentType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase)) return false;
        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    public static string? MaskSensitiveData(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return content;

        var masked = SensitiveJsonFieldRegex().Replace(content, "\"$1\":\"********\"");
        return masked.Length > MaxLoggedBodyLength
            ? masked[..MaxLoggedBodyLength] + "...[truncated]"
            : masked;
    }

    public static string MaskQuerySecrets(string queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString)) return queryString;
        return SensitiveQueryParamRegex().Replace(queryString, "$1=********");
    }

    // Matches password/adminPassword/smtpPassword/currentPassword/newPassword, apiKey, webhookSecret,
    // clientSecret, secret, token, accessToken, refreshToken, bearer, and authorization JSON fields.
    [GeneratedRegex(
        @"""(password|adminPassword|smtpPassword|currentPassword|newPassword|apiKey|webhookSecret|clientSecret|secret|token|accessToken|refreshToken|authorization|bearer)""\s*:\s*""(?:[^""\\]|\\.)*""",
        RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveJsonFieldRegex();

    [GeneratedRegex(@"([?&](?:token|access_token|refresh_token|apiKey|api_key|secret|password))=[^&]*", RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveQueryParamRegex();

    private static async Task<string> ReadBoundedStreamAsync(Stream stream, int maxChars)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var buffer = new char[maxChars + 1];
        var totalRead = 0;

        while (totalRead < buffer.Length)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead));
            if (read == 0) break;
            totalRead += read;
        }

        if (totalRead > maxChars)
        {
            return new string(buffer, 0, maxChars) + "...[truncated]";
        }

        return new string(buffer, 0, totalRead);
    }
}
