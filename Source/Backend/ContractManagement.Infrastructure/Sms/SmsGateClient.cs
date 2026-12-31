using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace ContractManagement.Infrastructure.Sms;

public sealed class SmsGateOptions
{
    public const string SectionName = "SmsGate";
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "https://api.sms-gate.app";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public int SimNumber { get; set; } = 1;
}

public interface ISmsGateClient
{
    Task SendAsync(string phoneNumber, string content, CancellationToken ct);
}

public sealed class SmsGateClient(HttpClient http, IOptions<SmsGateOptions> options) : ISmsGateClient
{
    public async Task SendAsync(string phoneNumber, string content, CancellationToken ct)
    {
        var config = options.Value;
        if (!config.Enabled || string.IsNullOrWhiteSpace(config.Username) || string.IsNullOrWhiteSpace(config.Password))
            throw new InvalidOperationException("SMSGate is disabled or missing credentials.");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{config.BaseUrl.TrimEnd('/')}/3rdparty/v1/messages");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{config.Username}:{config.Password}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = JsonContent.Create(
            new SmsGateMessage(
                new SmsGateTextMessage(content),
                [ToInternationalPhone(phoneNumber)],
                string.IsNullOrWhiteSpace(config.DeviceId) ? null : config.DeviceId,
                config.SimNumber
            )
        );
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            // SMSGate explains the refusal in the body (e.g. an unknown device id); keep it for the log.
            var reason = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"SMSGate HTTP {(int)response.StatusCode}: {(reason.Length > 300 ? reason[..300] : reason)}");
        }
    }

    private static string ToInternationalPhone(string phone)
    {
        var trimmed = phone.Trim();
        if (trimmed.StartsWith('+'))
            return "+" + new string(trimmed[1..].Where(char.IsAsciiDigit).ToArray());
        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("00", StringComparison.Ordinal))
            return "+" + digits[2..];
        if (digits.StartsWith('0'))
            return "+84" + digits[1..];
        return "+" + digits;
    }

    private sealed record SmsGateTextMessage([property: JsonPropertyName("text")] string Text);

    private sealed record SmsGateMessage(
        [property: JsonPropertyName("textMessage")] SmsGateTextMessage TextMessage,
        [property: JsonPropertyName("phoneNumbers")] string[] PhoneNumbers,
        [property: JsonPropertyName("deviceId")] string? DeviceId,
        [property: JsonPropertyName("simNumber")] int SimNumber
    );
}
