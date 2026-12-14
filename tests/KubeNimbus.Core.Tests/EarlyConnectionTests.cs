namespace KubeNimbus.Core.Tests;

/// <summary>
/// <see cref="EarlyConnection"/>: the connection opened while a credential plugin runs is the
/// one the first request uses, and a connection that cannot be used costs nothing but itself.
/// </summary>
public class EarlyConnectionTests
{
    [Test]
    public async Task The_first_request_uses_the_connection_opened_early_and_the_next_opens_its_own()
    {
        using var server = new ScriptedApiServer(_ => new ScriptedResponse(200, "{}"));
        using var handler = new SocketsHttpHandler();
        EarlyConnection.Start(server.Url)!.Attach(handler);
        using var client = new HttpClient(handler);

        await WaitForConnectionsAsync(server, 1);
        await Assert.That(server.Connections).IsEqualTo(1);

        // This server closes after each answer, so every request needs a connection.
        await client.GetStringAsync(server.Url + "/first");
        await Assert.That(server.Connections).IsEqualTo(1);
        await client.GetStringAsync(server.Url + "/second");
        await Assert.That(server.Connections).IsEqualTo(2);
    }

    [Test]
    public async Task A_connection_nobody_took_in_time_is_closed_and_the_request_opens_its_own()
    {
        using var server = new ScriptedApiServer(_ => new ScriptedResponse(200, "{}"));
        using var handler = new SocketsHttpHandler();
        EarlyConnection.Start(server.Url, TimeSpan.FromMilliseconds(50))!.Attach(handler);
        using var client = new HttpClient(handler);
        await WaitForConnectionsAsync(server, 1);
        await Task.Delay(300);

        await Assert.That(await client.GetStringAsync(server.Url)).IsEqualTo("{}");
        await Assert.That(server.Connections).IsEqualTo(2);
    }

    [Test]
    public async Task An_early_attempt_that_failed_leaves_the_requests_own_failure()
    {
        string url;
        using (var gone = new ScriptedApiServer(_ => new ScriptedResponse(200, "{}")))
        {
            url = gone.Url;
        }

        using var handler = new SocketsHttpHandler();
        EarlyConnection.Start(url)!.Attach(handler);
        using var client = new HttpClient(handler);

        HttpRequestException? failure = null;
        try { await client.GetStringAsync(url); }
        catch (HttpRequestException e) { failure = e; }

        await Assert.That(failure).IsNotNull();
        await Assert.That(TransportFailure.Is(failure!)).IsTrue();
    }

    private static async Task WaitForConnectionsAsync(ScriptedApiServer server, int count)
    {
        for (var i = 0; i < 200 && server.Connections < count; i++)
        {
            await Task.Delay(10);
        }
    }
}
