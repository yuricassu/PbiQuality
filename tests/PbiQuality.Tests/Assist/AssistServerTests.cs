using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiQuality.Assist;
using PbiQuality.Core.Proposals;
using PbiQuality.Tests.Rules;

namespace PbiQuality.Tests.Assist;

/// <summary>The real pipe, with a name that no window has.</summary>
public class AssistServerTests
{
    private readonly string _name = $"pbiquality-teste-{Guid.NewGuid():N}";
    private readonly AssistWindow _window = new(AssistWindow.Read(M.Model([M.Measure("a", "1")])));

    private AssistServer Server(TimeSpan? limit = null, AssistWindow? window = null) => new((window ?? _window).Answers) { PipeName = _name, TransferLimit = limit ?? TimeSpan.FromSeconds(60) };

    private async Task<NamedPipeClientStream> ConnectAsync(int milliseconds = 30_000)
    {
        var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        try { await client.ConnectAsync(milliseconds); return client; }
        catch { await client.DisposeAsync(); throw; }
    }

    private static AssistRequest Request(string tool = AssistTools.ListReports, string arguments = "{}", int version = AssistPipe.Version) => new(version, tool, JsonDocument.Parse(arguments).RootElement);

    /// <summary>Outside of the threads of xUnit, as many as the cores: with all of them busy, the server would give up between the connection and the request.</summary>
    private Task<AssistResponse> AskAsync(AssistRequest? request = null) => Task.Run(async () =>
    {
        await using var client = await ConnectAsync();
        await AssistPipe.WriteAsync(client, request ?? Request(), default);
        return await AssistPipe.ReadAsync<AssistResponse>(client, default).WaitAsync(TimeSpan.FromSeconds(20));
    });

    [Fact]
    public async Task There_is_a_pipe_only_while_it_is_on()
    {
        Assert.False(IsThere());
        var server = Server();
        Assert.False(IsThere());
        Assert.Null(server.Start());
        Assert.True(IsThere());
        Assert.Equal(new(AssistPipe.Version, """{"report":"4321","file_name":"Vendas.pbix","is_ready":true}"""), await AskAsync());
        await server.DisposeAsync();
        await server.DisposeAsync();
        Assert.False(IsThere());
        await Assert.ThrowsAsync<TimeoutException>(() => ConnectAsync(100));
        Assert.Throws<ObjectDisposedException>(() => server.Start());

        await using var again = Server(); // turned on again in the same window
        Assert.Null(again.Start());
        Assert.False((await AskAsync()).IsError);

        bool IsThere() => Directory.GetFiles(@"\\.\pipe\").Any(p => p.EndsWith(_name, StringComparison.Ordinal));
    }

    /// <summary>Before the request is answered, and again before the answer leaves.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1, true)]
    public async Task Without_the_permission_nothing_leaves_and_it_is_off(int yes, bool throws = false)
    {
        var (asked, refused) = (0, 0);
        await using var server = new AssistServer(_window.Answers, () => Interlocked.Increment(ref asked) <= yes || (throws ? throw new IOException("preso") : false)) { PipeName = _name, TransferLimit = TimeSpan.FromSeconds(60) };
        server.Refused += () => Interlocked.Increment(ref refused);
        server.Start();
        await Assert.ThrowsAnyAsync<IOException>(() => AskAsync());
        Assert.Equal((true, yes + 1, 1), (server.IsStopped, asked, refused));
        await Assert.ThrowsAsync<TimeoutException>(() => ConnectAsync(100));
    }

    [Fact]
    public async Task Another_version_and_a_wrong_request_are_answered()
    {
        await using var server = Server();
        server.Start();
        Assert.Contains("atualize", (await AskAsync(Request(version: 99))).Text);
        Assert.True((await AskAsync(Request("outra"))).IsError);
        Assert.True((await AskAsync(Request(AssistTools.ReadModel, "[1]"))).IsError);
    }

    [Fact]
    public async Task Many_can_ask_at_the_same_time()
    {
        await using var server = Server();
        server.Start();
        var answers = await Task.WhenAll(Enumerable.Range(0, AssistServer.Places * 4).Select(_ => AskAsync()));
        Assert.All(answers, a => Assert.False(a.IsError));
    }

    /// <summary>The longest answer, for who reads it slowly, arrives whole.</summary>
    [Fact]
    public async Task An_answer_is_not_cut_when_it_is_read_slowly()
    {
        var window = new AssistWindow(AssistWindow.Read(M.Model([M.Measure("a", new string('ç', 200_000))])));
        await using var server = Server(window: window);
        server.Start();
        await using var client = await ConnectAsync();
        await AssistPipe.WriteAsync(client, Request(AssistTools.ReadMeasures, """{"report":"4321","reading":1}"""), default);
        await Task.Delay(700);
        var answer = await AssistPipe.ReadAsync<AssistResponse>(client, default);
        Assert.InRange(answer.Text.Length, 39_000, AssistTools.MaxAnswerLength);
        Assert.NotNull(JsonNode.Parse(answer.Text)!["next_cursor"]);
    }

    /// <summary>
    /// Silent, closed in the middle, not of this protocol, too big, and one that asks and does not read. It once stopped for good, in a whole run with two cores, and
    /// it was not found why (it did not happen again in 15 runs): the limit makes it say where, instead of holding every other test.
    /// </summary>
    [Fact]
    public async Task A_bad_connection_loses_only_itself()
    {
        var step = "start";
        var work = Task.Run(RunAsync);
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromMinutes(3))) != work) Assert.Fail($"It stopped at: {Volatile.Read(ref step)}");
        await work;

        async Task RunAsync()
        {
            await using var server = Server(TimeSpan.FromSeconds(3));
            server.Start();
            var open = new List<NamedPipeClientStream>();
            for (var round = 0; round < AssistServer.Places * 3 / 4; round++) // two of each stay: more than there are places
            {
                At($"silent {round}");
                open.Add(await ConnectAsync());
                At($"closed {round}");
                await using (var closed = await ConnectAsync()) { }
                At($"half {round}");
                await using (var half = await ConnectAsync()) await TryAsync(() => half.WriteAsync(new byte[] { 50, 0, 0, 0, 1 }).AsTask());
                At($"garbage {round}");
                await using (var garbage = await ConnectAsync()) await TryAsync(() => garbage.WriteAsync("GET / HTTP/1.1\r\n\r\n"u8.ToArray()).AsTask());
                At($"huge {round}");
                await using (var huge = await ConnectAsync()) await TryAsync(() => huge.WriteAsync(BitConverter.GetBytes(int.MaxValue)).AsTask());
                At($"deaf, connecting {round}");
                var deaf = await ConnectAsync();
                At($"deaf, writing {round}");
                await TryAsync(() => AssistPipe.WriteAsync(deaf, Request(), default));
                open.Add(deaf);
            }
            At("a good one");
            Assert.False((await AskAsync()).IsError);
            At("closing the clients");
            foreach (var client in open) await client.DisposeAsync();
            At("every place");
            await EveryPlaceAnswersAsync();
            At("closing the server");
        }

        void At(string now) => Volatile.Write(ref step, now);

        // The server may cut it before it ends: that is what is expected of it.
        static async Task TryAsync(Func<Task> write) { try { await write(); } catch (IOException) { } }
    }

    /// <summary>All of them connected at the same time: a place that was lost would make the last ones wait for nothing.</summary>
    private Task EveryPlaceAnswersAsync() => Task.Run(async () =>
    {
        var clients = await Task.WhenAll(Enumerable.Range(0, AssistServer.Places).Select(_ => ConnectAsync()));
        foreach (var client in clients) await AssistPipe.WriteAsync(client, Request(), default);
        foreach (var client in clients) Assert.False((await AssistPipe.ReadAsync<AssistResponse>(client, default).WaitAsync(TimeSpan.FromSeconds(30))).IsError);
        foreach (var client in clients) await client.DisposeAsync();
    });

    /// <summary>Who comes and leaves before the server waits for it: that end of the pipe takes nobody else, and another has to be opened.</summary>
    [Fact]
    public async Task Who_leaves_at_once_does_not_take_a_place_with_it()
    {
        for (var round = 0; round < 10; round++)
        {
            await using var server = Server();
            Assert.Null(server.Start());
            Parallel.For(0, AssistServer.Places, _ => { using var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut); client.Connect(30_000); });
            await EveryPlaceAnswersAsync();
        }
    }

    [Fact]
    public async Task It_can_be_turned_on_again_while_someone_still_holds_the_old_connection()
    {
        var first = Server();
        Assert.Null(first.Start());
        Assert.Throws<InvalidOperationException>(() => first.Start());
        await using var old = await ConnectAsync();
        first.Stop();
        first.Stop();
        await using var second = Server();
        Assert.Null(second.Start());
        await EveryPlaceAnswersAsync();
        await first.DisposeAsync();
    }

    /// <summary>Windows may close the old pipe a little after it is turned off (seen 5 times in 18000): that is not another program.</summary>
    [Fact]
    public async Task A_name_that_gets_free_soon_is_waited_for()
    {
        var closing = new NamedPipeServerStream(_name, PipeDirection.InOut, AssistServer.Places, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
        var free = new Thread(() => { Thread.Sleep(100); closing.Dispose(); }); // its own: the ones of xUnit may all be busy
        free.Start();
        await using var server = Server();
        Assert.Null(server.Start());
        free.Join();
        Assert.False((await AskAsync()).IsError);
    }

    [Fact]
    public async Task A_name_that_another_program_has_is_not_used()
    {
        await using (var other = new NamedPipeServerStream(_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly))
        {
            await using var refused = Server();
            Assert.Contains("outro programa", refused.Start());
        }
        await using var server = Server();
        Assert.Null(server.Start());
        // Nor can another take a place in it, nor is one free after a connection ends.
        await AskAsync();
        Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(_name, PipeDirection.InOut, AssistServer.Places, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly));
    }

    [Fact]
    public async Task Turning_it_off_leaves_nothing_of_what_was_being_answered()
    {
        var arrived = new TaskCompletionSource();
        var never = new TaskCompletionSource<DaxProblem?>();
        var window = new AssistWindow(AssistWindow.Read(M.Model([M.Measure("a", "1")])), new FakeChecker((_, _) => { arrived.TrySetResult(); return never.Task; }));
        var server = Server(window: window);
        server.Start();
        await using var client = await ConnectAsync();
        await AssistPipe.WriteAsync(client, Request(AssistTools.ProposeChanges,
            """{"report":"4321","reading":1,"changes":[{"kind":"measure_dax","table":"medidas","name":"a","value":"2","reason":"r"}]}"""), default);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<IOException>(() => AssistPipe.ReadAsync<AssistResponse>(client, default));
        Assert.Empty(window.Inbox.List());
        Assert.Empty(window.Log.Readings);
    }

    /// <summary>The same pipe, asked through the network of this same computer: Windows takes it for another one.</summary>
    [Fact]
    public async Task Who_comes_by_the_network_is_not_answered()
    {
        await using var server = Server();
        server.Start();
        await using var client = new NamedPipeClientStream(Environment.MachineName, _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(3000);
            await AssistPipe.WriteAsync(client, Request(), default);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { return; } // Windows did not even let it in, as where there is no network
        await Assert.ThrowsAnyAsync<IOException>(() => AssistPipe.ReadAsync<AssistResponse>(client, default).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_name_is_the_one_that_the_bridge_looks_for() =>
        Assert.Equal(ListedReport.PipeOf(ListedReport.IdOf(Environment.ProcessId)), new AssistServer(_window.Answers).PipeName);
}
