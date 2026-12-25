using System.Diagnostics;
using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>A backend as a child process: starting it, stopping it, and each way it can end first.</summary>
public sealed class Processes
{
    [Fact]
    public void What_it_prints_on_either_stream_is_passed_on()
    {
        var printed = new List<string>();
        using var backend = Kit.Start(print: printed.Add);
        backend.Hello();

        _ = backend.Call("Kit.shout", 0, [new CelValue(Value.Of("hi"))]);

        Assert.Equal(["hi", "hi"], printed);
    }

    [Fact]
    public void A_command_that_can_t_run_is_refused()
    {
        var refused = Assert.Throws<ClaimRefusedException>(static () => new BackendProcess(["proofmark-no-such-backend"], AppContext.BaseDirectory, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), static _ => { }));

        Assert.Equal("PM1001", refused.Code);
        Assert.StartsWith("the backend did not start: 'proofmark-no-such-backend' can't run", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_that_ends_before_hello_says_why_on_its_error_stream()
    {
        var printed = new List<string>();
        using (var backend = new BackendConnection(new BackendProcess(["dotnet", "no-such.dll"], AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), line => { lock (printed) { printed.Add(line); } })))
        {
            var refused = Assert.Throws<ClaimRefusedException>(backend.Hello);
            Assert.StartsWith("the backend did not start: the backend stopped: it exited with code ", refused.Message, StringComparison.Ordinal);
        }

        Assert.NotEmpty(printed);
    }

    [Fact]
    public void A_call_past_its_time_stops_the_process()
    {
        using var backend = Kit.Start(seconds: 30);
        backend.Hello();
        using var late = Kit.Start(seconds: 3);
        late.Hello();

        var refused = Assert.Throws<ClaimRefusedException>(() => late.Call("Kit.sleep", 0, [new CelValue(Value.Of(600_000L))]));

        Assert.Equal(("PM1002", "the backend stopped: it took more than 3 s"), (refused.Code, refused.Message));
    }

    [Fact]
    public void Starting_has_a_time_of_its_own()
    {
        using var never = new BackendConnection(new BackendProcess(["sleep", "600"], AppContext.BaseDirectory, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(30), static _ => { }));
        using var slow = new BackendConnection(new BackendProcess(["sh", "-c", "sleep 1; exec dotnet Proofmark.KitBackend.dll"], AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1), static _ => { }));

        var refused = Assert.Throws<ClaimRefusedException>(never.Hello);
        slow.Hello();

        Assert.Equal(("PM1001", "the backend did not start: the backend stopped: it took more than 1.5 s"), (refused.Code, refused.Message));
    }

    [Fact]
    public void One_told_to_do_more_after_it_ended_still_says_how_it_ended()
    {
        using var process = new BackendProcess(Kit.Command, AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), static _ => { });
        process.Send("""{"op":"call","member":"Kit.exit","overload":0,"arguments":[{"int":"3"}]}""");
        Assert.Null(process.Receive());

        for (var i = 0; i < 3; i++)
        {
            process.Send(new string('x', 100_000));
        }

        Assert.Equal("exited with code 3", process.Ending());
    }

    [Fact]
    public void One_that_closes_its_output_and_stays_has_stopped()
    {
        using var process = new BackendProcess(["sh", "-c", "exec >&-; exec sleep 600"], AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), static _ => { });

        Assert.Null(process.Receive());
        Assert.Equal("closed its output", process.Ending());
    }

    [Fact]
    public void One_that_ignores_the_end_of_its_input_is_stopped()
    {
        var process = new BackendProcess(Kit.Command, AppContext.BaseDirectory, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), static _ => { });
        process.Send("""{"op":"call","member":"Kit.sleep","overload":0,"arguments":[{"int":"600000"}]}""");
        var watch = Stopwatch.StartNew();

        process.Dispose();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void A_claim_after_one_that_stops_the_backend_runs_in_another()
    {
        var started = 0;
        using var runner = new ClaimRunner(() =>
        {
            started++;
            return Kit.Start();
        });

        var results = Kit.Run(runner, "Kit.exit", "3 -- exit() --> runs", "4 -- exit() --> runs");

        Assert.Equal(["PM1002", "PM1002"], results.Select(static result => result.Code));
        Assert.EndsWith("the backend stopped: it exited with code 4", results[1].Message, StringComparison.Ordinal);
        Assert.Equal(2, started);
    }
}
