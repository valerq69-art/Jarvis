using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.App.Services;

/// <summary>
/// Ответы на обычные вопросы через NVIDIA API (совместим с OpenAI).
/// Ключ: %LOCALAPPDATA%\JARVIS\nvidia-key.txt. Модель (необязательно): nvidia-model.txt.
/// Без файла с ключом ничего никуда не отправляется.
/// </summary>
public sealed class AiChat
{
    public const string DefaultModel = "z-ai/glm-5.3-flash";
    public const string DefaultVisionModel = "nvidia/nemotron-3.5-super-vl-120b-a12b";
    private const string Endpoint = "https://integrate.api.nvidia.com/v1/chat/completions";
    private const string SystemPrompt =
        "Ты голосовой помощник Джарвис. Отвечай по-русски, коротко, одним-тремя предложениями, " +
        "обычным текстом без разметки, списков и эмодзи: ответ будет прочитан вслух. Если не знаешь, так и скажи.";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly string _keyFile;
    private readonly string _modelFile;
    private readonly string _visionModelFile;
    private readonly string _styleFile;
    private CancellationTokenSource? _current;

    // Память разговора: только в оперативной памяти, забывается после паузы или перезапуска.
    private const int MaxTurns = 6;
    private static readonly TimeSpan ForgetAfter = TimeSpan.FromMinutes(10);
    private readonly List<(string Question, string Answer)> _history = new();
    private DateTime _lastAnswer;

    public AiChat(string dataDir)
    {
        _keyFile = Path.Combine(dataDir, "nvidia-key.txt");
        _modelFile = Path.Combine(dataDir, "nvidia-model.txt");
        _visionModelFile = Path.Combine(dataDir, "nvidia-vision-model.txt");
        _styleFile = Path.Combine(dataDir, "nvidia-style.txt");
    }

    /// <summary>Ждёт ли нейросеть продолжения разговора после последнего ответа.</summary>
    public bool ExpectsMore { get; private set; }

    public bool IsConfigured => ReadLine(_keyFile) is not null;

    /// <summary>Прерывает текущий запрос (слово-стоп).</summary>
    public void Cancel() => _current?.Cancel();

    /// <summary>Возвращает ответ; null — запрос отменён или фраза без имени обращена не к JARVIS. Ошибки — исключением с понятным текстом.</summary>
    public async Task<string?> AskAsync(string question, byte[]? screenJpeg = null, bool followUp = false)
    {
        var key = ReadLine(_keyFile) ?? throw new InvalidOperationException("Нет ключа NVIDIA");
        var model = screenJpeg is null
            ? ReadLine(_modelFile) ?? DefaultModel
            : ReadLine(_visionModelFile) ?? DefaultVisionModel;
        _current?.Cancel();
        var cts = _current = new CancellationTokenSource();
        if (DateTime.UtcNow - _lastAnswer > ForgetAfter) _history.Clear();
        var system = followUp
            ? SystemPrompt + " Эта фраза сказана без твоего имени. Если это не вопрос и не просьба к тебе " +
              "(обрывок речи, телевизор, разговор с другим человеком), ответь ровно одним словом: ПРОПУСК."
            : SystemPrompt;
        // Нейросеть не знает «сегодня»: берём дату и время с часов компьютера.
        system += " Сейчас " + DateTime.Now.ToString("dddd, d MMMM yyyy 'года', HH:mm", CultureInfo.GetCultureInfo("ru-RU")) + ".";
        // Характер помощника (необязательно): свой текст в nvidia-style.txt, читается при каждом вопросе.
        if (ReadLine(_styleFile) is { } style) system += " " + style;
        system += " В самом конце ответа поставь метку [ДАЛЬШЕ], если собеседник, скорее всего, продолжит разговор " +
                  "(ты задал вопрос или объяснил то, о чём захочется спросить ещё), или [КОНЕЦ], если ответ законченный " +
                  "(короткий факт, время, благодарность, прощание).";
        var messages = new List<object> { new { role = "system", content = system } };
        foreach (var turn in _history)
        {
            messages.Add(new { role = "user", content = turn.Question });
            messages.Add(new { role = "assistant", content = turn.Answer });
        }
        // Картинка уходит только с этим вопросом; в памяти разговора остаётся один текст.
        object content = screenJpeg is null ? question : new object[]
        {
            new { type = "text", text = "На картинке мой экран. Ответь по-русски. " + question },
            new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + Convert.ToBase64String(screenJpeg) } },
        };
        messages.Add(new { role = "user", content });
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            var body = new Dictionary<string, object>
            {
                ["model"] = model,
                ["max_tokens"] = 4096,
                ["temperature"] = 0.5,
                ["messages"] = messages,
            };
            // Nemotron по умолчанию долго «рассуждает» и может не дойти до самого ответа.
            if (model.Contains("nemotron", StringComparison.OrdinalIgnoreCase))
                body["chat_template_kwargs"] = new { enable_thinking = false };
            request.Content = JsonContent.Create(body);
            using var response = await _http.SendAsync(request, cts.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"NVIDIA API: ошибка {(int)response.StatusCode} (модель {model})");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            var message = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
            var text = message.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            text = Regex.Replace(text, "<think>.*?</think>", "", RegexOptions.Singleline);
            var expectsMore = text.Contains("[ДАЛЬШЕ]", StringComparison.OrdinalIgnoreCase);
            text = Regex.Replace(text, @"\[\s*(ДАЛЬШЕ|КОНЕЦ)\s*\]", "", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "[*#`_]", "").Trim();
            if (text.Length == 0) throw new InvalidOperationException("NVIDIA API: пустой ответ");
            if (cts.IsCancellationRequested) return null;
            if (followUp && text.StartsWith("ПРОПУСК", StringComparison.OrdinalIgnoreCase)) return null;
            _history.Add((question, text));
            if (_history.Count > MaxTurns) _history.RemoveAt(0);
            _lastAnswer = DateTime.UtcNow;
            ExpectsMore = expectsMore || text.EndsWith('?');
            return text;
        }
        catch (OperationCanceledException)
        {
            if (cts.IsCancellationRequested) return null;
            throw new InvalidOperationException("NVIDIA API не ответил за 60 секунд");
        }
    }

    private static string? ReadLine(string file)
    {
        try
        {
            var s = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            return s.Length == 0 ? null : s;
        }
        catch (IOException) { return null; }
    }
}
