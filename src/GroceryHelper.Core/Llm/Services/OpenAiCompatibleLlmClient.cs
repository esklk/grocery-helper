using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using GroceryHelper.Core.Catalog;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Core.Llm.Services;

public sealed class OpenAiCompatibleLlmClient : ILlmClient
{
    private const string IngredientsPrompt =
        "Ты помощник по составлению списка покупок. Для блюда верни список продуктов, по одному в строке, " +
        "в формате «Название», «Название N» (N штук на ОДНУ порцию, только для штучных продуктов: яйца, помидоры, куриные ножки) " +
        "или «Название N г» / «Название N мл» (вес или объём на ОДНУ порцию для сыпучих и жидких продуктов). " +
        "Без нумерации, без вводных слов. Не больше 12 строк.";

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly ILogger<OpenAiCompatibleLlmClient>? _log;

    public OpenAiCompatibleLlmClient(
        HttpClient http,
        LlmOptions options,
        ILogger<OpenAiCompatibleLlmClient>? log = null)
    {
        _http = http;
        _options = options;
        _log = log;
    }

    public async Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct)
    {
        var content = await ChatAsync(IngredientsPrompt, dishName, ct);
        return content is null ? null : LlmResponseParser.CleanIngredients(content);
    }

    public async Task<string?> SuggestCategoryAsync(
        string product,
        IReadOnlyList<string> categories,
        CancellationToken ct)
    {
        var system =
            "Выбери для продукта ровно одну категорию магазина из списка и ответь только её названием. Категории: " +
            string.Join("; ", categories) + ".";
        var content = await ChatAsync(system, product, ct);
        return content is null ? null : LlmResponseParser.PickCategory(content, categories);
    }

    public async Task<IReadOnlyList<ProductCategoryAssignment>?> SuggestCategoriesAsync(
        IReadOnlyList<string> products,
        IReadOnlyList<string> categories,
        CancellationToken ct)
    {
        if (products.Count == 0)
        {
            return Array.Empty<ProductCategoryAssignment>();
        }

        var system =
            "Для каждого продукта из списка выбери ровно одну категорию магазина из разрешённого списка. " +
            "Ответь только валидным JSON в формате {\"categories\":[{\"product\":\"...\",\"category\":\"...\"}]}. " +
            "Включи каждый продукт ровно один раз, сохрани его название точно как во входном списке. " +
            "В поле category укажи только точное название одной категории. Категории: " +
            string.Join("; ", categories) + ".";
        var user = JsonSerializer.Serialize(products);
        var content = await ChatAsync(system, user, ct);
        return content is null
            ? null
            : LlmResponseParser.ParseProductCategories(content, products, categories);
    }

    private async Task<string?> ChatAsync(string system, string user, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            return null;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));

            var body = new
            {
                model = string.IsNullOrEmpty(_options.Model) ? null : _options.Model,
                messages = new[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = user },
                },
                temperature = 0.2,
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, _options.Url)
            {
                Content = JsonContent.Create(body, mediaType: null, options: Json)
            };
            if (string.Equals(_options.ApiKeyHeader, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            }
            else
            {
                request.Headers.Add(_options.ApiKeyHeader, _options.ApiKey);
            }

            using var response = await _http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                _log?.LogWarning("LLM returned HTTP {Status}", (int)response.StatusCode);
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(timeout.Token);
            return LlmResponseParser.ExtractContent(json);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            _log?.LogWarning(exception, "LLM request failed");
            return null;
        }
    }
}
