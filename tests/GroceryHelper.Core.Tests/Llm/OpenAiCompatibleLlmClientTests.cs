using System.Net;
using System.Text;
using GroceryHelper.Core.Catalog;
using GroceryHelper.Core.Llm;
using GroceryHelper.Core.Llm.Services;

namespace GroceryHelper.Core.Tests.Llm;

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
            Encoding.UTF8,
            "application/json")
    };

    [Fact]
    public async Task Suggests_ingredients_and_sends_bearer_header()
    {
        var handler = new StubHandler { Respond = () => Ok("1. Картошка 2\nЛук") };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://llm.test/v1/chat/completions", ApiKey = "k", Model = "m" });

        var result = await client.SuggestIngredientsAsync("Драники", CancellationToken.None);

        Assert.Equal("Картошка 2\nЛук", result);
        Assert.Equal("https://llm.test/v1/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("k", handler.Request.Headers.Authorization.Parameter);
        using var body = System.Text.Json.JsonDocument.Parse(handler.Body!);
        Assert.Equal("Драники", body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.Contains("\"model\":\"m\"", handler.Body);
    }

    [Fact]
    public async Task Uses_custom_api_key_header_and_omits_empty_model()
    {
        var handler = new StubHandler { Respond = () => Ok("Овощи") };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://x.test/c", ApiKey = "secret", ApiKeyHeader = "api-key" });

        var result = await client.SuggestCategoryAsync("Лук", new[] { "Фрукты", "Овощи" }, CancellationToken.None);

        Assert.Equal("Овощи", result);
        Assert.Equal("secret", handler.Request!.Headers.GetValues("api-key").Single());
        Assert.DoesNotContain("\"model\"", handler.Body);
    }

    [Fact]
    public async Task Suggests_categories_for_all_products_in_one_request()
    {
        var products = new[] { "Картошка", "Молоко" };
        var handler = new StubHandler
        {
            Respond = () => Ok(
                """{"categories":[{"product":"Молоко","category":"Молочка"},{"product":"Картошка","category":"Овощи"}]}""")
        };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://llm.test/v1/chat/completions", ApiKey = "k", Model = "m" });

        var result = await client.SuggestCategoriesAsync(
            products,
            new[] { "Овощи", "Молочка" },
            CancellationToken.None);

        Assert.Equal(
            new[]
            {
                new ProductCategoryAssignment("Картошка", "Овощи"),
                new ProductCategoryAssignment("Молоко", "Молочка")
            },
            result);
        using var body = System.Text.Json.JsonDocument.Parse(handler.Body!);
        var messages = body.RootElement.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Contains("Молочка", messages[0].GetProperty("content").GetString());
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(products),
            messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Invalid_batch_response_returns_null()
    {
        var handler = new StubHandler { Respond = () => Ok("""{"categories":[]}""") };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://llm.test/v1/chat/completions", ApiKey = "k", Model = "m" });

        Assert.Null(await client.SuggestCategoriesAsync(
            new[] { "Картошка" },
            new[] { "Овощи" },
            CancellationToken.None));
    }

    [Fact]
    public async Task Http_error_gives_null()
    {
        var handler = new StubHandler
        {
            Respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }

    [Fact]
    public async Task Exception_gives_null()
    {
        var handler = new StubHandler { Respond = () => throw new HttpRequestException("boom") };
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(handler),
            new LlmOptions { Url = "https://x.test/c", ApiKey = "k" });

        Assert.Null(await client.SuggestIngredientsAsync("Борщ", CancellationToken.None));
    }
}
