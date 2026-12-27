using Himgiri.API.Middleware;

namespace Himgiri.Tests.Unit;

public class ApiAuditLoggingMiddlewareTests
{
    [Fact]
    public void MaskSensitiveData_MasksAllSecretJsonFields()
    {
        const string raw = """
            {"email":"a@b.com","password":"p1","adminPassword":"p2","smtpPassword":"p3","apiKey":"k1","webhookSecret":"w1","refreshToken":"rt1","token":"jwt1","accessToken":"at1","clientSecret":"cs1"}
            """;

        var masked = ApiAuditLoggingMiddleware.MaskSensitiveData(raw)!;

        Assert.Contains("\"email\":\"a@b.com\"", masked);
        Assert.DoesNotContain("p1", masked);
        Assert.DoesNotContain("p2", masked);
        Assert.DoesNotContain("p3", masked);
        Assert.DoesNotContain("k1", masked);
        Assert.DoesNotContain("w1", masked);
        Assert.DoesNotContain("rt1", masked);
        Assert.DoesNotContain("jwt1", masked);
        Assert.DoesNotContain("at1", masked);
        Assert.DoesNotContain("cs1", masked);
        Assert.Contains("\"apiKey\":\"********\"", masked);
        Assert.Contains("\"webhookSecret\":\"********\"", masked);
        Assert.Contains("\"refreshToken\":\"********\"", masked);
    }

    [Fact]
    public void MaskSensitiveData_TruncatesOversizedPayloads()
    {
        var oversized = new string('x', ApiAuditLoggingMiddleware.MaxLoggedBodyLength + 500);
        var masked = ApiAuditLoggingMiddleware.MaskSensitiveData(oversized)!;

        Assert.EndsWith("...[truncated]", masked);
        Assert.Equal(ApiAuditLoggingMiddleware.MaxLoggedBodyLength + "...[truncated]".Length, masked.Length);
    }

    [Fact]
    public void MaskQuerySecrets_MasksTokenAndApiKeyParams()
    {
        const string raw = "?mobile=9999999999&token=secret-order-tok&apiKey=my-key&pincode=411057";
        var masked = ApiAuditLoggingMiddleware.MaskQuerySecrets(raw);

        Assert.Contains("mobile=9999999999", masked);
        Assert.Contains("pincode=411057", masked);
        Assert.Contains("token=********", masked);
        Assert.Contains("apiKey=********", masked);
        Assert.DoesNotContain("secret-order-tok", masked);
        Assert.DoesNotContain("my-key", masked);
    }
}
