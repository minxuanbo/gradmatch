
using System.Net;
using System.Text.RegularExpressions;

internal static class AuthHttpClient
{
    public static HttpClient Create(Uri address, bool useCookies = true)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = useCookies };
        // 测试机未全局信任开发证书时，仅对 localhost 精确匹配指定的证书。
        if (address.Host == "localhost" &&
            Environment.GetEnvironmentVariable("GRADUATION_TEST_CERT_SHA256") is { Length: 64 } pin)
        {
            handler.ServerCertificateCustomValidationCallback = (request, cert, chain, errors) =>
                request.RequestUri?.Host == "localhost" && cert != null &&
                cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)
                    .Equals(pin, StringComparison.OrdinalIgnoreCase) &&
                (errors == System.Net.Security.SslPolicyErrors.None ||
                 errors == System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors &&
                 chain != null && chain.ChainStatus.All(s =>
                    s.Status == System.Security.Cryptography.X509Certificates.X509ChainStatusFlags.UntrustedRoot));
        }
        return new HttpClient(handler) { BaseAddress = address };
    }

    public static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string account, string password, string? returnUrl = null)
    {
        using var page = await client.GetAsync("/login");
        page.EnsureSuccessStatusCode();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Account"] = account,
            ["Password"] = password,
            ["__RequestVerificationToken"] = await TokenAsync(page),
            ["ReturnUrl"] = returnUrl ?? ""
        });
        return await client.PostAsync("/login", form);
    }

    public static async Task<string> TokenAsync(HttpResponseMessage response)
    {
        var token = Regex.Match(await HtmlAsync(response), "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Require(token.Success, "表单缺少防伪令牌。");
        return token.Groups[1].Value;
    }

    public static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    public static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
