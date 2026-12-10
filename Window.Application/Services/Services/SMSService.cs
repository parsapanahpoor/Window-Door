using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kavenegar.Core.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Window.Application.Services.Interfaces;
using Window.Application.Services.Services;

namespace Window.Application.Services.Implementation
{
    public class SMSService : ISMSService
    {
        private readonly HttpClient _client;
        private readonly IConfiguration _configuration;
        private readonly ILogger<SMSService> _logger;

        public SMSService(HttpClient client, IConfiguration configuration, ILogger<SMSService> logger)
        {
            _client = client;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<SendResult?> SendLookupSMS(string receptor, string token, string? token2, string? token3, string template)
        {
            var apiKey = _configuration["kavenegar:recoveryApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                _logger.LogWarning("Kavenegar lookup API key is missing.");
                return null;
            }

            var useToken20 = string.Equals(template, _configuration["SmsNotifications:SellerInformationStatusChanged:Template"]?.Trim()
                ?? SmsNotificationQueue.SellerStatusTemplate, StringComparison.Ordinal) || new[] { "SellerRegisteredAdmin", "SellerReviewRequestedAdmin" }
                .Select(kind => _configuration[$"SmsNotifications:{kind}:Template"]?.Trim())
                .Any(name => !string.IsNullOrEmpty(name) && name != "Register" &&
                    string.Equals(name, template, StringComparison.Ordinal));
            var parameters = new Dictionary<string, string?>
            {
                ["receptor"] = receptor,
                ["token"] = token,
                ["token3"] = token3,
                ["template"] = template,
                ["type"] = "sms"
            };
            // Status and admin templates use the provider's multiword token. Keep OTP/reminder contracts intact.
            parameters[useToken20 ? "token20" : "token2"] = useToken20 ? FormatStoreName(token2) : token2;
            using var form = new FormUrlEncodedContent(parameters);

            try
            {
                using var response = await _client.PostAsync($"{Uri.EscapeDataString(apiKey.Trim())}/verify/lookup.json", form);
                var result = await response.Content.ReadFromJsonAsync<LookupResponse>();
                var message = result?.Entries?.FirstOrDefault();
                if (response.IsSuccessStatusCode && result?.Return?.Status == 200 &&
                    message is { Messageid: > 0, Status: 1 or 2 or 4 or 5 or 10 })
                {
                    return message;
                }

                _logger.LogWarning(
                    "Kavenegar lookup was not accepted. HTTP {HttpStatus}, API {ApiStatus}, message {MessageStatus}.",
                    (int)response.StatusCode, result?.Return?.Status, message?.Status);
            }
            catch (HttpRequestException)
            {
                _logger.LogWarning("Kavenegar lookup request failed.");
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Kavenegar lookup request timed out.");
            }
            catch (JsonException)
            {
                _logger.LogWarning("Kavenegar lookup returned an invalid response.");
            }

            return null;
        }

        private static string FormatStoreName(string? value)
        {
            var words = (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var display = words.Length <= 9 ? string.Join(" ", words)
                : string.Join(" ", words.Take(8)) + " " + string.Join("\u200c", words.Skip(8));
            return string.Concat(display.EnumerateRunes().Take(100));
        }
        public async Task<SendResult?> SendSimpleSMS(string receptor, string message)
        {
            Kavenegar.KavenegarApi api = new Kavenegar.KavenegarApi(_configuration["kavenegar:apikey"]);
            var result = await api.Send("10008663", receptor, message);
            return result;
        }

        private sealed record LookupResponse(
            [property: JsonPropertyName("return")] LookupStatus? Return,
            SendResult[]? Entries);

        private sealed record LookupStatus(int Status);
    }
}
