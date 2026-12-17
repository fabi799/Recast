using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using SkiaSharp;

namespace ConversorUniversal.Core.NotesToMarkdown;

/// <summary>
/// Optional 100 % localhost-only client for OpenAI-compatible local Vision LLMs
/// (LM Studio, Ollama /v1, llama.cpp server, etc.).
/// Strictly blocks any non-localhost host to guarantee zero cloud leakage and anti-SSRF.
/// </summary>
public sealed class LocalVisionClient
{
    public const string AntiHallucinationSystemPrompt =
        "Transcribe fielmente TODO el contenido de esta página de apuntes a Markdown limpio en el idioma original. " +
        "NO resumas, NO inventes contenido ni omitas texto. Usa encabezados `#`/`##`, listas `-`, tablas Markdown " +
        "y fórmulas en LaTeX (`$...$` en línea, `$$...$$` en bloque). Si hay un esquema o diagrama relevante, " +
        "descríbelo brevemente entre corchetes `[Diagrama: ...]`. Si una palabra es ilegible, escribe `[ilegible]`.";

    private static readonly HashSet<string> AllowedLocalHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost",
        "127.0.0.1",
        "::1"
    };

    private readonly HttpMessageHandler? _customHandler;

    public LocalVisionClient(HttpMessageHandler? customHandler = null)
    {
        _customHandler = customHandler;
    }

    /// <summary>
    /// Validates that <paramref name="baseUrl"/> points strictly to localhost (http/https,
    /// no userinfo, host in {localhost, 127.0.0.1, ::1}). Throws InvalidOperationException
    /// BEFORE any HttpRequestMessage is created.
    /// </summary>
    public static Uri ValidateLocalhostBaseUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("La URL base de Visión Local está vacía.");
        }

        var trimmed = baseUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"URL de Visión Local inválida: '{trimmed}'.");
        }

        if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Esquema no permitido para Visión Local: '{uri.Scheme}'. Solo se permite http o https en localhost.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("Bloqueado por seguridad: no se permiten credenciales (user:pass@) en la URL de Visión Local.");
        }

        var normalizedHost = uri.Host.Trim('[', ']');
        if (!AllowedLocalHosts.Contains(normalizedHost))
        {
            throw new InvalidOperationException(
                $"Bloqueado por privacidad (100 % local): el host '{uri.Host}' no es localhost. " +
                "Solo se permiten localhost, 127.0.0.1 o ::1.");
        }

        return uri;
    }

    public static string PrepareImageDataUrl(string imagePath, int maxImageDimension = 1600)
    {
        var safeMax = Math.Clamp(maxImageDimension, 512, 4096);
        using var original = SKBitmap.Decode(WindowsPathHelper.ToExtendedPath(imagePath))
            ?? throw new InvalidOperationException($"No se pudo decodificar la imagen '{Path.GetFileName(imagePath)}' con SkiaSharp.");

        SKBitmap target = original;
        SKBitmap? resized = null;

        try
        {
            var longest = Math.Max(original.Width, original.Height);
            if (longest > safeMax)
            {
                var scale = (double)safeMax / longest;
                var newW = Math.Max(1, (int)Math.Round(original.Width * scale));
                var newH = Math.Max(1, (int)Math.Round(original.Height * scale));
                resized = original.Resize(new SKImageInfo(newW, newH), SKFilterQuality.High)
                    ?? throw new InvalidOperationException("No se pudo redimensionar la imagen para Visión Local.");
                target = resized;
            }

            using var image = SKImage.FromBitmap(target);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 85)
                ?? throw new InvalidOperationException("No se pudo codificar la imagen a JPEG.");

            return "data:image/jpeg;base64," + Convert.ToBase64String(encoded.ToArray());
        }
        finally
        {
            resized?.Dispose();
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(
        string baseUrl,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateLocalhostBaseUrl(baseUrl);
        var endpoint = BuildEndpoint(validated, "models");

        using var http = CreateClient(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        ApplyOptionalBearerAuth(request, apiKey);

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"El servidor local devolvió HTTP {(int)response.StatusCode} al listar modelos.");
        }

        using var doc = JsonDocument.Parse(body);
        var models = new List<string>();
        if (doc.RootElement.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataProp.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idProp))
                {
                    var id = idProp.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        models.Add(id);
                    }
                }
            }
        }

        return models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<string> TranscribeImageAsync(
        string imagePath,
        LocalVisionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Strictly validate localhost BEFORE preparing any HTTP request
        var validated = ValidateLocalhostBaseUrl(options.BaseUrl);
        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new InvalidOperationException("Selecciona o escribe el nombre del modelo de Visión Local antes de ejecutar.");
        }

        var dataUrl = PrepareImageDataUrl(imagePath, options.MaxImageDimension);
        var endpoint = BuildEndpoint(validated, "chat/completions");
        var timeoutSeconds = Math.Clamp(options.PageTimeoutSeconds, 15, 600);
        var maxTokens = Math.Clamp(options.MaxTokens, 256, 16384);

        var payload = new
        {
            model = options.Model.Trim(),
            stream = false,
            temperature = 0.1,
            max_tokens = maxTokens,
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = AntiHallucinationSystemPrompt
                },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "Transcribe esta página de apuntes a Markdown fiel y completo." },
                        new { type = "image_url", image_url = new { url = dataUrl } }
                    }
                }
            }
        };

        var json = JsonSerializer.Serialize(payload);

        using var http = CreateClient(TimeSpan.FromSeconds(timeoutSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        ApplyOptionalBearerAuth(request, options.ApiKey);

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Visión Local devolvió HTTP {(int)response.StatusCode}.");
        }

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var contentProp))
            {
                if (contentProp.ValueKind == JsonValueKind.String)
                {
                    return (contentProp.GetString() ?? string.Empty).Trim();
                }

                if (contentProp.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var part in contentProp.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                        {
                            sb.Append(txt.GetString());
                        }
                    }

                    return sb.ToString().Trim();
                }
            }
        }

        throw new InvalidOperationException("La respuesta de Visión Local no contiene 'choices[0].message.content'.");
    }

    private HttpClient CreateClient(TimeSpan timeout)
    {
        var client = _customHandler is not null
            ? new HttpClient(_customHandler, disposeHandler: false)
            : new HttpClient();
        client.Timeout = timeout;
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));
        return client;
    }

    private static void ApplyOptionalBearerAuth(HttpRequestMessage request, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
    }

    private static Uri BuildEndpoint(Uri validatedBase, string relativeSegment)
    {
        var baseText = validatedBase.AbsoluteUri.TrimEnd('/');
        return new Uri($"{baseText}/{relativeSegment.TrimStart('/')}", UriKind.Absolute);
    }
}
