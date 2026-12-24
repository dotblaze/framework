using System.Collections.Concurrent;
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Drivers;

internal sealed class SqsQueueConnector : IQueueConnector
{
    // The client keeps its connections open, and looked-up queue URLs do not change.
    readonly ConcurrentDictionary<string, SqsQueue> queues = new();

    public IWorkableQueue Connect(string connection, IConfigurationSection config) => queues.GetOrAdd(connection, _ =>
    {
        var settings = Aws.Configure(new AmazonSQSConfig(), key => config[key]);
        var client = Aws.Credentials(key => config[key]) is { } credentials ? new AmazonSQSClient(credentials, settings) : new AmazonSQSClient(settings);
        return new SqsQueue(client, config["prefix"], config["suffix"], config.GetValue("retry_after", 90));
    });
}

/// <summary>
/// Amazon SQS. A received job stays hidden for retry_after seconds; releasing it sets when it shows up again, and SQS
/// itself counts the attempts. Queues are not created: make them in AWS first.
/// </summary>
internal sealed class SqsQueue(IAmazonSQS sqs, string? prefix, string? suffix, int retryAfterSeconds) : IWorkableQueue
{
    static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(15);
    const int MaxVisibilitySeconds = 12 * 60 * 60;
    readonly ConcurrentDictionary<string, string> urls = new();

    static bool IsFifo(string queue) => queue.EndsWith(".fifo", StringComparison.Ordinal);

    internal async Task<string> Url(string queue)
    {
        if (queue.StartsWith("https://", StringComparison.Ordinal) || queue.StartsWith("http://", StringComparison.Ordinal)) return queue;
        // The name of a FIFO queue must end in ".fifo", also with a suffix.
        var name = string.IsNullOrEmpty(suffix) ? queue : IsFifo(queue) ? queue[..^5] + suffix + ".fifo" : queue + suffix;
        if (!string.IsNullOrEmpty(prefix)) return $"{prefix.TrimEnd('/')}/{name}";
        if (urls.TryGetValue(name, out var known)) return known;
        return urls[name] = (await sqs.GetQueueUrlAsync(name)).QueueUrl;
    }

    public async Task Push(string payload, string queue, TimeSpan? delay)
    {
        var request = new SendMessageRequest(await Url(queue), payload);
        if (delay is { TotalSeconds: > 0 } wait)
        {
            if (wait > MaxDelay) throw new NotSupportedException("SQS delays a job by at most 15 minutes. Use the database or redis driver, or the scheduler.");
            if (IsFifo(queue)) throw new NotSupportedException("SQS cannot delay single jobs of a FIFO queue; set a delay on the queue itself.");
            request.DelaySeconds = (int)Math.Ceiling(wait.TotalSeconds);
        }
        if (IsFifo(queue))
        {
            // One group: the jobs of the queue run one after the other, in order. The id is new for every push, since SQS
            // silently drops a repeated one, and a failed job may be retried within its five minutes.
            request.MessageGroupId = queue[..^5];
            request.MessageDeduplicationId = Guid.NewGuid().ToString("N");
        }
        await sqs.SendMessageAsync(request);
    }

    public async Task<ReservedJob?> Pop(string queue)
    {
        var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest(await Url(queue))
        {
            MaxNumberOfMessages = 1, VisibilityTimeout = retryAfterSeconds, MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        });
        if (response.Messages is not [var message, ..]) return null;
        return new ReservedJob(message.MessageId, queue, message.Body, int.Parse(message.Attributes["ApproximateReceiveCount"], CultureInfo.InvariantCulture))
        { Reservation = message.ReceiptHandle };
    }

    public async Task Delete(ReservedJob job) => await sqs.DeleteMessageAsync(await Url(job.Queue), (string)job.Reservation!);

    public async Task Release(ReservedJob job, int delaySeconds) => await sqs.ChangeMessageVisibilityAsync(
        await Url(job.Queue), (string)job.Reservation!, Math.Clamp(delaySeconds, 0, MaxVisibilitySeconds));

    /// <summary>Approximate, like every count SQS gives.</summary>
    public async Task<long> Size(string queue)
    {
        var counts = await sqs.GetQueueAttributesAsync(await Url(queue),
            ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesDelayed", "ApproximateNumberOfMessagesNotVisible"]);
        return (long)counts.ApproximateNumberOfMessages + counts.ApproximateNumberOfMessagesDelayed + counts.ApproximateNumberOfMessagesNotVisible;
    }

    public async Task<long> Clear(string queue)
    {
        var size = await Size(queue);
        await sqs.PurgeQueueAsync(await Url(queue));
        return size;
    }
}
