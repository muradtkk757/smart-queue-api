using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SmartQueue.Api.DTOs;

namespace SmartQueue.Tests;

public sealed class PostgreSqlConcurrencyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [PostgresFact]
    public async Task CallNext_TwoOperatorsSingleCustomer_ExactlyOneWins()
    {
        using var factory = new PostgresWebApplicationFactory();
        await factory.InitializeCleanDatabaseAsync();
        using var client = factory.CreateClient();

        var enqueueResponse = await client.PostAsJsonAsync("/api/queue", new { name = "Murad" });
        Assert.Equal(HttpStatusCode.Created, enqueueResponse.StatusCode);

        // Synchronize both operator requests to fire simultaneously
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var op1 = Task.Run(async () =>
        {
            await barrier.Task;
            return await client.PostAsync("/api/queue/next", null);
        });

        var op2 = Task.Run(async () =>
        {
            await barrier.Task;
            return await client.PostAsync("/api/queue/next", null);
        });

        barrier.SetResult();
        var responses = await Task.WhenAll(op1, op2);

        var okResponses = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        var notFoundResponses = responses.Where(r => r.StatusCode == HttpStatusCode.NotFound).ToList();

        Assert.Single(okResponses);
        Assert.Single(notFoundResponses);

        var claimed = await okResponses[0].Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(claimed);
        Assert.Equal("Murad", claimed.Name);
        Assert.Equal("Serving", claimed.Status);
    }

    [PostgresFact]
    public async Task CallNext_TwentyConcurrentOperatorsWithTenWaiting_ZeroDuplicates()
    {
        using var factory = new PostgresWebApplicationFactory();
        await factory.InitializeCleanDatabaseAsync();
        using var client = factory.CreateClient();

        const int customerCount = 10;
        const int operatorCount = 20;

        for (var i = 1; i <= customerCount; i++)
        {
            var resp = await client.PostAsJsonAsync("/api/queue", new { name = $"Customer-{i}" });
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, operatorCount)
            .Select(_ => Task.Run(async () =>
            {
                await barrier.Task;
                return await client.PostAsync("/api/queue/next", null);
            }))
            .ToArray();

        barrier.SetResult();
        var responses = await Task.WhenAll(tasks);

        var okResponses = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        var notFoundResponses = responses.Where(r => r.StatusCode == HttpStatusCode.NotFound).ToList();

        Assert.Equal(customerCount, okResponses.Count);
        Assert.Equal(operatorCount - customerCount, notFoundResponses.Count);

        var claimedEntries = new List<QueueEntryResponse>();
        foreach (var response in okResponses)
        {
            var entry = await response.Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
            Assert.NotNull(entry);
            Assert.Equal("Serving", entry.Status);
            claimedEntries.Add(entry);
        }

        // Verify every waiting customer was claimed at most once (0 duplicates)
        var distinctIds = claimedEntries.Select(e => e.Id).Distinct().ToList();
        Assert.Equal(customerCount, distinctIds.Count);

        var remainingWaiting = await client.GetFromJsonAsync<List<QueueItemResponse>>("/api/queue", JsonOptions);
        Assert.NotNull(remainingWaiting);
        Assert.Empty(remainingWaiting);
    }

    [PostgresFact]
    public async Task Complete_ConcurrentRequestsForSameCustomer_OnlyOneSucceeds()
    {
        using var factory = new PostgresWebApplicationFactory();
        await factory.InitializeCleanDatabaseAsync();
        using var client = factory.CreateClient();

        var created = await (await client.PostAsJsonAsync("/api/queue", new { name = "Leyla" }))
            .Content.ReadFromJsonAsync<QueueItemResponse>(JsonOptions);
        Assert.NotNull(created);

        var nextResponse = await client.PostAsync("/api/queue/next", null);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 5)
            .Select(_ => Task.Run(async () =>
            {
                await barrier.Task;
                return await client.PostAsync($"/api/queue/{created.Id}/complete", null);
            }))
            .ToArray();

        barrier.SetResult();
        var responses = await Task.WhenAll(tasks);

        var okResponses = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        var conflictResponses = responses.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToList();

        Assert.Single(okResponses);
        Assert.Equal(4, conflictResponses.Count);

        var completed = await okResponses[0].Content.ReadFromJsonAsync<QueueEntryResponse>(JsonOptions);
        Assert.NotNull(completed);
        Assert.Equal("Completed", completed.Status);
    }
}
