using Crawler.Api.Background;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crawler.Tests;

public class OutboxPublisherTests
{
    private record Sent(string Topic, string Key, string Payload, IReadOnlyDictionary<string, string> Headers);

    /// <summary>Fake broker: fails for the payloads in <see cref="Broken"/>.</summary>
    private class FakePublisher : IMessagePublisher
    {
        public List<Sent> Messages { get; } = [];
        public HashSet<string> Broken { get; } = [];

        public Task PublishAsync(
            string topic, string key, string payload, IReadOnlyDictionary<string, string> headers,
            CancellationToken cancellationToken)
        {
            if (Broken.Contains(payload))
            {
                throw new InvalidOperationException("Kafka is down");
            }
            Messages.Add(new Sent(topic, key, payload, headers));
            return Task.CompletedTask;
        }
    }

    private readonly FakePublisher _broker = new();
    private readonly TestClock _clock = new();
    private readonly ServiceProvider _services;

    public OutboxPublisherTests()
    {
        var databaseName = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<CrawlerDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .AddScoped<IOutboxRepository, OutboxRepository>()
            .BuildServiceProvider();
    }

    private Task Poll(int batchSize = 50) => new OutboxPublisher(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _broker,
        Microsoft.Extensions.Options.Options.Create(new OutboxOptions { BatchSize = batchSize }),
        _clock,
        NullLogger<OutboxPublisher>.Instance).PublishPendingAsync(CancellationToken.None);

    private async Task<OutboxMessage> Save(string payload, int minute = 0)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
        var message = new OutboxMessage
        {
            MessageId = Guid.NewGuid(), JobId = Guid.NewGuid(), Topic = "crawl-jobs", Payload = payload,
            CreatedAt = new DateTime(2026, 1, 1, 9, minute, 0, DateTimeKind.Utc)
        };
        db.Add(message);
        await db.SaveChangesAsync();
        return message;
    }

    private async Task<OutboxMessage> Load(OutboxMessage message)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CrawlerDbContext>()
            .OutboxMessages.SingleAsync(saved => saved.Id == message.Id);
    }

    [Fact]
    public async Task Publishes_with_key_and_headers_and_sets_SentAt()
    {
        var message = await Save("a");

        await Poll();

        var sent = Assert.Single(_broker.Messages);
        var jobId = message.JobId.ToString();
        Assert.Equal(("crawl-jobs", jobId, "a"), (sent.Topic, sent.Key, sent.Payload));
        Assert.Equal(jobId, sent.Headers["correlationId"]);
        Assert.Equal(message.MessageId.ToString(), sent.Headers["messageId"]);
        Assert.Equal("1", sent.Headers["attempt"]);
        Assert.Equal(_clock.Now.UtcDateTime, (await Load(message)).SentAt);
    }

    [Fact]
    public async Task Does_not_send_a_sent_message_again()
    {
        await Save("a");

        await Poll();
        await Poll();

        Assert.Single(_broker.Messages);
    }

    [Fact]
    public async Task Failed_message_stays_unsent_and_is_retried()
    {
        var message = await Save("a");
        _broker.Broken.Add("a");

        await Poll();

        var failed = await Load(message);
        Assert.Equal((null, 1, "Kafka is down"), (failed.SentAt, failed.Attempts, failed.LastError));

        _broker.Broken.Clear();
        await Poll();

        var sent = await Load(message);
        Assert.Equal((2, null), (sent.Attempts, sent.LastError));
        Assert.NotNull(sent.SentAt);
        Assert.Equal("2", _broker.Messages.Single().Headers["attempt"]);
    }

    [Fact]
    public async Task One_bad_message_does_not_block_the_others()
    {
        await Save("bad", minute: 0);
        await Save("good", minute: 1);
        _broker.Broken.Add("bad");

        await Poll();

        Assert.Equal("good", Assert.Single(_broker.Messages).Payload);
    }

    [Fact]
    public async Task Sends_the_oldest_messages_first()
    {
        await Save("new", minute: 5);
        await Save("old", minute: 1);

        await Poll(batchSize: 1);

        Assert.Equal("old", Assert.Single(_broker.Messages).Payload);
    }
}
