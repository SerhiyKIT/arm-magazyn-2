using System.Net;

namespace ArmHelper.Core.Services;

/// <summary>
/// Перевірка ключа ШІ: запит списку моделей. Нічого не надсилає, крім самого ключа,
/// і нічого не витрачає з ліміту генерації.
/// </summary>
public static class AiKeyCheck
{
    public const string Gemini = "gemini";
    public const string Claude = "claude";

    public static async Task<(bool ok, string message)> TestAsync(string provider, string key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key)) return (false, "Ключ порожній.");
        using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        using var req = provider == Claude
            ? new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models")
            : new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1beta/models");
        if (provider == Claude)
        {
            req.Headers.Add("x-api-key", key.Trim());
            req.Headers.Add("anthropic-version", "2023-06-01");
        }
        else req.Headers.Add("x-goog-api-key", key.Trim());
        try
        {
            using var r = await h.SendAsync(req, ct);
            return r.StatusCode switch
            {
                HttpStatusCode.OK => (true, "Ключ працює."),
                HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    (false, "Ключ не підходить. Перевірте, чи скопійовано його повністю."),
                HttpStatusCode.TooManyRequests => (true, "Ключ правильний, але зараз вичерпано ліміт запитів. Спробуйте пізніше."),
                _ => (false, $"Сервіс відповів помилкою ({(int)r.StatusCode}). Спробуйте пізніше."),
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (false, "Немає зв'язку із сервісом ШІ. Перевірте інтернет.");
        }
    }
}
