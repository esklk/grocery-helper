> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 8: LLM-клиент

**Files:**
- Create: `src/GroceryHelper/Llm/ILlmClient.cs`, `src/GroceryHelper/Llm/LlmOptions.cs`, `src/GroceryHelper/Llm/LlmResponseParser.cs`, `src/GroceryHelper/Llm/OpenAiCompatibleLlmClient.cs`
- Test: `tests/GroceryHelper.Tests/Llm/LlmResponseParserTests.cs`, `tests/GroceryHelper.Tests/Llm/OpenAiCompatibleLlmClientTests.cs`

**Interfaces:**
- Consumes: `IngredientTextParser`.
- Produces:
  - `interface ILlmClient { Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct); Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct); }` — оба метода возвращают `null` при любой недоступности или непригодном ответе. Первый возвращает текст в формате `IngredientTextParser`.
  - `NullLlmClient : ILlmClient` (всегда `null`).
  - `LlmOptions { string Url; string ApiKey; string Model; string ApiKeyHeader = "Authorization" }`.
  - `LlmResponseParser.ExtractContent(string json) : string?`, `.CleanIngredients(string content) : string?`, `.PickCategory(string answer, IReadOnlyList<string> categories) : string?`.
  - `OpenAiCompatibleLlmClient(HttpClient http, LlmOptions options, ILogger<OpenAiCompatibleLlmClient>? log = null)`.

- [ ] **Step 1: Создать `ILlmClient.cs` и `LlmOptions.cs`**

```csharp
// ILlmClient.cs
namespace GroceryHelper.Llm;

public interface ILlmClient
{
    Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct);
    Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct);
}

public sealed class NullLlmClient : ILlmClient
{
    public Task<string?> SuggestIngredientsAsync(string dishName, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct) => Task.FromResult<string?>(null);
}
```

```csharp
// LlmOptions.cs
namespace GroceryHelper.Llm;

public sealed class LlmOptions
{
    /// <summary>Full chat-completions URL. Empty = LLM disabled.</summary>
    public string Url { get; set; } = "";
    public string ApiKey { get; set; } = "";
    /// <summary>Model name for OpenAI-compatible APIs; leave empty for Azure OpenAI deployments.</summary>
    public string Model { get; set; } = "";
    /// <summary>"Authorization" (Bearer) or e.g. "api-key" for Azure OpenAI.</summary>
    public string ApiKeyHeader { get; set; } = "Authorization";
}
```

- [ ] **Step 2: Написать падающие тесты парсера `LlmResponseParserTests.cs`**

```csharp
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Llm;

public class LlmResponseParserTests
{
    [Fact]
    public void Extracts_message_content()
        => Assert.Equal("привет", LlmResponseParser.ExtractContent("""{"choices":[{"message":{"content":"привет"}}]}"""));

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"error":"x"}""")]
    public void Bad_payloads_give_null(string json)
        => Assert.Null(LlmResponseParser.ExtractContent(json));

    [Fact]
    public void Cleans_fences_numbering_and_limits_lines()
    {
        var content = "```\n1. Картошка 2\n2. Лук\n```";
        Assert.Equal("Картошка 2\nЛук", LlmResponseParser.CleanIngredients(content));
    }

    [Fact]
    public void Empty_ingredients_give_null()
        => Assert.Null(LlmResponseParser.CleanIngredients("```\n```"));

    [Fact]
    public void Ingredients_are_capped_at_15_lines()
    {
        var content = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"Продукт{i}"));
        Assert.Equal(15, LlmResponseParser.CleanIngredients(content)!.Split('\n').Length);
    }

    private static readonly string[] Cats = { "Фрукты", "Овощи", "Рыба и морепродукты", "Хлеб" };

    [Theory]
    [InlineData("Овощи.", "Овощи")]
    [InlineData("  рыба и морепродукты ", "Рыба и морепродукты")]
    [InlineData("Категория: Хлеб", "Хлеб")]
    public void Picks_category_mentioned_in_answer(string answer, string expected)
        => Assert.Equal(expected, LlmResponseParser.PickCategory(answer, Cats));

    [Fact]
    public void Unknown_answer_gives_null()
        => Assert.Null(LlmResponseParser.PickCategory("Не знаю", Cats));
}
```

- [ ] **Step 3: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~LlmResponseParserTests"`
Expected: ошибка компиляции.

- [ ] **Step 4: Реализовать `LlmResponseParser.cs`**

```csharp
using System.Text.Json;
using GroceryHelper.Core;

namespace GroceryHelper.Llm;

public static class LlmResponseParser
{
    private const int MaxIngredientLines = 15;

    public static string? ExtractContent(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var choices = doc.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0) return null;
            return choices[0].GetProperty("message").GetProperty("content").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string? CleanIngredients(string content)
    {
        var withoutFences = string.Join("\n", content.Split('\n')
            .Where(l => !l.TrimStart().StartsWith("```", StringComparison.Ordinal)));
        var parsed = IngredientTextParser.Parse(withoutFences).Take(MaxIngredientLines).ToList();
        return parsed.Count == 0 ? null : IngredientTextParser.Format(parsed);
    }

    public static string? PickCategory(string answer, IReadOnlyList<string> categories)
    {
        var lower = answer.ToLowerInvariant();
        return categories
            .Where(c => lower.Contains(c.ToLowerInvariant(), StringComparison.Ordinal))
            .OrderByDescending(c => c.Length)
            .FirstOrDefault();
    }
}
```

- [ ] **Step 5: Запустить тесты парсера**

Run: `dotnet test --filter "FullyQualifiedName~LlmResponseParserTests"`
Expected: все passed.

- [ ] **Step 6: Написать падающие тесты клиента `OpenAiCompatibleLlmClientTests.cs`**

```csharp
using System.Net;
using System.Text;
using GroceryHelper.Llm;

namespace GroceryHelper.Tests.Llm;

public class OpenAiCompatibleLlmClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string? Body;
        public Func<HttpResponseMessage> Respond = () => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return Respond();
        }
    }

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } }),
            Encoding.UTF8, "application/json")
    };

    [Fact]
    public async Task Suggests_ingredients_and_sends_bearer_header()
    {
        var h = new StubHandler { Respond = () => Ok("1. Картошка 2\nЛук") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h),
            new LlmOptions { Url = "https://llm.test/v1/chat/completions", ApiKey = "k", Model = "m" });

        var result = await client.SuggestIngredientsAsync("Драники", CancellationToken.None);

        Assert.Equal("Картошка 2\nЛук", result);
        Assert.Equal("https://llm.test/v1/chat/completions", h.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", h.Request.Headers.Authorization!.Scheme);
        Assert.Equal("k", h.Request.Headers.Authorization.Parameter);
        Assert.Contains("Драники", h.Body);
        Assert.Contains("\"model\":\"m\"", h.Body);
    }

    [Fact]
    public async Task Uses_custom_api_key_header_and_omits_empty_model()
    {
        var h = new StubHandler { Respond = () => Ok("Овощи") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h),
            new LlmOptions { Url = "https://x.test/c", ApiKey = "secret", ApiKeyHeader = "api-key" });

        var result = await client.SuggestCategoryAsync("Лук", new[] { "Фрукты", "Овощи" }, CancellationToken.None);

        Assert.Equal("Овощи", result);
        Assert.Equal("secret", h.Request!.Headers.GetValues("api-key").Single());
        Assert.DoesNotContain("\"model\"", h.Body);
    }

    [Fact]
    public async Task Http_error_gives_null()
    {
        var h = new StubHandler { Respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError) };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h), new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }

    [Fact]
    public async Task Exception_gives_null()
    {
        var h = new StubHandler { Respond = () => throw new HttpRequestException("boom") };
        var client = new OpenAiCompatibleLlmClient(new HttpClient(h), new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }
}
```

- [ ] **Step 7: Запустить, убедиться что падает**

Run: `dotnet test --filter "FullyQualifiedName~OpenAiCompatibleLlmClientTests"`
Expected: ошибка компиляции.

- [ ] **Step 8: Реализовать `OpenAiCompatibleLlmClient.cs`**

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace GroceryHelper.Llm;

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

    public OpenAiCompatibleLlmClient(HttpClient http, LlmOptions options, ILogger<OpenAiCompatibleLlmClient>? log = null)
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

    public async Task<string?> SuggestCategoryAsync(string product, IReadOnlyList<string> categories, CancellationToken ct)
    {
        var system = "Выбери для продукта ровно одну категорию магазина из списка и ответь только её названием. Категории: "
                     + string.Join("; ", categories) + ".";
        var content = await ChatAsync(system, product, ct);
        return content is null ? null : LlmResponseParser.PickCategory(content, categories);
    }

    private async Task<string?> ChatAsync(string system, string user, CancellationToken ct)
    {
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

            using var req = new HttpRequestMessage(HttpMethod.Post, _options.Url)
            {
                Content = JsonContent.Create(body, mediaType: null, options: Json)
            };
            if (string.Equals(_options.ApiKeyHeader, "Authorization", StringComparison.OrdinalIgnoreCase))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            else
                req.Headers.Add(_options.ApiKeyHeader, _options.ApiKey);

            using var resp = await _http.SendAsync(req, timeout.Token);
            if (!resp.IsSuccessStatusCode)
            {
                _log?.LogWarning("LLM returned HTTP {Status}", (int)resp.StatusCode);
                return null;
            }
            return LlmResponseParser.ExtractContent(await resp.Content.ReadAsStringAsync(timeout.Token));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log?.LogWarning(ex, "LLM request failed");
            return null;
        }
    }
}
```

- [ ] **Step 9: Запустить все тесты LLM**

Run: `dotnet test --filter "FullyQualifiedName~Llm"`
Expected: все passed.

- [ ] **Step 10: Commit**

```bash
git add -A
git commit -m "feat: LLM client for ingredient and category suggestions

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
```
