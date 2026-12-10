using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SmartQueue.Api.DTOs;

namespace SmartQueue.Tests;

public sealed class QueueApiTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Enqueue_ValidCustomer_Returns201WithLocationAndPosition()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var firstResponse = await client.PostAsJsonAsync("/api/queue", new { name = "  Murad  " });
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.NotNull(firstResponse.Headers.Location);

        var firstItem = await firstResponse.Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(firstItem);
        Assert.True(firstItem.Id > 0);
        Assert.Equal("Murad", firstItem.Name);
        Assert.Equal("Waiting", firstItem.Status);
        Assert.Equal(1, firstItem.Position);

        var secondResponse = await client.PostAsJsonAsync("/api/queue", new { name = "Leyla" });
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);

        var secondItem = await secondResponse.Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(secondItem);
        Assert.Equal(2, secondItem.Position);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Enqueue_EmptyOrWhitespaceName_Returns400ProblemDetails(string invalidName)
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/queue", new { name = invalidName });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
    }

    [Fact]
    public async Task Enqueue_NameExceedingMaxLength_Returns400()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var oversizedName = new string('A', 101);
        var response = await client.PostAsJsonAsync("/api/queue", new { name = oversizedName });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetWaitingQueue_WhenEmpty_Returns200WithEmptyArray()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/queue");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = await response.Content.ReadFromJsonAsync<List<QueueItemResponse>>(JsonOptions);
        Assert.NotNull(items);
        Assert.Empty(items);
    }

    [Fact]
    public async Task GetWaitingQueue_ReturnsCustomersInFifoOrderWithPositions()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/queue", new { name = "Aysel" });
        await client.PostAsJsonAsync("/api/queue", new { name = "Tural" });
        await client.PostAsJsonAsync("/api/queue", new { name = "Nigar" });

        var response = await client.GetAsync("/api/queue");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = await response.Content.ReadFromJsonAsync<List<QueueItemResponse>>(JsonOptions);
        Assert.NotNull(items);
        Assert.Equal(3, items.Count);
        Assert.Equal(["Aysel", "Tural", "Nigar"], items.Select(i => i.Name).ToArray());
        Assert.Equal([1, 2, 3], items.Select(i => i.Position!.Value).ToArray());
    }

    [Fact]
    public async Task GetById_WaitingCustomer_ReturnsCustomerWithRecalculatedPosition()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var first = await (await client.PostAsJsonAsync("/api/queue", new { name = "First" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        var second = await (await client.PostAsJsonAsync("/api/queue", new { name = "Second" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);

        Assert.NotNull(first);
        Assert.NotNull(second);

        var initialSecond = await client.GetFromJsonAsync<QueueItemResponse>($"/api/queue/{second.Id}", JsonOptions);
        Assert.NotNull(initialSecond);
        Assert.Equal(2, initialSecond.Position);

        var deleteFirst = await client.DeleteAsync($"/api/queue/{first.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteFirst.StatusCode);

        var updatedSecond = await client.GetFromJsonAsync<QueueItemResponse>($"/api/queue/{second.Id}", JsonOptions);
        Assert.NotNull(updatedSecond);
        Assert.Equal(1, updatedSecond.Position);
    }

    [Fact]
    public async Task GetById_ServingCustomer_ReturnsNullPosition()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var created = await (await client.PostAsJsonAsync("/api/queue", new { name = "Murad" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(created);

        var nextResponse = await client.PostAsync("/api/queue/next", null);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);

        var fetched = await client.GetFromJsonAsync<QueueItemResponse>($"/api/queue/{created.Id}", JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal("Serving", fetched.Status);
        Assert.Null(fetched.Position);
    }

    [Fact]
    public async Task GetById_NonExistentId_Returns404ProblemDetails()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/queue/9999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(problem);
        Assert.Equal(404, problem.Status);
    }

    [Fact]
    public async Task CallNext_TransitionsEarliestWaitingCustomerToServingAndRemovesFromWaitingList()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/queue", new { name = "CustomerOne" });
        await client.PostAsJsonAsync("/api/queue", new { name = "CustomerTwo" });

        var nextResponse = await client.PostAsync("/api/queue/next", null);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);

        var called = await nextResponse.Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(called);
        Assert.Equal("CustomerOne", called.Name);
        Assert.Equal("Serving", called.Status);

        var waitingList = await client.GetFromJsonAsync<List<QueueItemResponse>>("/api/queue", JsonOptions);
        Assert.NotNull(waitingList);
        Assert.Single(waitingList);
        Assert.Equal("CustomerTwo", waitingList[0].Name);
        Assert.Equal(1, waitingList[0].Position);
    }

    [Fact]
    public async Task CallNext_WhenQueueIsEmpty_Returns404ProblemDetails()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/queue/next", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(problem);
        Assert.Equal(404, problem.Status);
    }

    [Fact]
    public async Task Delete_ExistingCustomer_Returns204AndRemovesEntry()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var created = await (await client.PostAsJsonAsync("/api/queue", new { name = "ToDelete" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(created);

        var deleteResponse = await client.DeleteAsync($"/api/queue/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await client.GetAsync($"/api/queue/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task Delete_NonExistentCustomer_Returns404()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.DeleteAsync("/api/queue/424242");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OpenApiDocument_IsAccessibleAndIncludesQueueEndpoints()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.TryGetProperty("paths", out var paths));
        Assert.True(paths.TryGetProperty("/api/queue", out _));
        Assert.True(paths.TryGetProperty("/api/queue/next", out _));
        Assert.True(paths.TryGetProperty("/api/queue/{id}", out _));
        Assert.True(paths.TryGetProperty("/api/queue/{id}/complete", out _));
    }

    [Fact]
    public async Task Complete_ServingCustomer_Returns200AndMarksCompleted()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/queue", new { name = "Aysel" });
        var called = await (await client.PostAsync("/api/queue/next", null))
            .Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(called);

        var completeResponse = await client.PostAsync($"/api/queue/{called.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, completeResponse.StatusCode);

        var completed = await completeResponse.Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(completed);
        Assert.Equal(called.Id, completed.Id);
        Assert.Equal("Completed", completed.Status);
    }

    [Fact]
    public async Task Complete_WaitingCustomer_Returns409Conflict()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var created = await (await client.PostAsJsonAsync("/api/queue", new { name = "WaitingUser" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(created);

        var response = await client.PostAsync($"/api/queue/{created.Id}/complete", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(problem);
        Assert.Equal(409, problem.Status);
    }

    [Fact]
    public async Task Complete_AlreadyCompletedCustomer_Returns409Conflict()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/queue", new { name = "Murad" });
        var called = await (await client.PostAsync("/api/queue/next", null))
            .Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(called);

        var firstComplete = await client.PostAsync($"/api/queue/{called.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, firstComplete.StatusCode);

        var secondComplete = await client.PostAsync($"/api/queue/{called.Id}/complete", null);
        Assert.Equal(HttpStatusCode.Conflict, secondComplete.StatusCode);
    }

    [Fact]
    public async Task Complete_NonExistentCustomer_Returns404NotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/queue/888888/complete", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetQueue_WithStatusFilter_ReturnsMatchingEntries()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/queue", new { name = "One" });
        await client.PostAsJsonAsync("/api/queue", new { name = "Two" });
        await client.PostAsJsonAsync("/api/queue", new { name = "Three" });

        var firstCalled = await (await client.PostAsync("/api/queue/next", null))
            .Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(firstCalled);
        await client.PostAsync($"/api/queue/{firstCalled.Id}/complete", null);
        await client.PostAsync("/api/queue/next", null);

        var serving = await client.GetFromJsonAsync<List<QueueItemResponse>>("/api/queue?status=Serving", JsonOptions);
        Assert.NotNull(serving);
        Assert.Single(serving);
        Assert.Equal("Two", serving[0].Name);
        Assert.Null(serving[0].Position);

        var completed = await client.GetFromJsonAsync<List<QueueItemResponse>>("/api/queue?status=Completed", JsonOptions);
        Assert.NotNull(completed);
        Assert.Single(completed);
        Assert.Equal("One", completed[0].Name);
        Assert.Null(completed[0].Position);

        var all = await client.GetFromJsonAsync<List<QueueItemResponse>>("/api/queue?status=All", JsonOptions);
        Assert.NotNull(all);
        Assert.Equal(3, all.Count);
        Assert.Equal("Completed", all[0].Status);
        Assert.Null(all[0].Position);
        Assert.Equal("Serving", all[1].Status);
        Assert.Null(all[1].Position);
        Assert.Equal("Waiting", all[2].Status);
        Assert.Equal(1, all[2].Position);

        var invalid = await client.GetAsync("/api/queue?status=Invalid");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task HealthEndpoint_Returns200Healthy()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Connected", json.RootElement.GetProperty("database").GetString());
    }

    [Fact]
    public async Task SwaggerUi_IsAccessible()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Swagger UI", html, StringComparison.OrdinalIgnoreCase);
    }
}
