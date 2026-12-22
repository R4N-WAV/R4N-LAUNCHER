using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;

namespace R4N.Launcher.Tests;

public class OperationLedgerTests
{
    private const string Id = "r4n.test";
    private static OpProgress P(OpStage s, double? f = null, OpKind k = OpKind.Install, string id = Id) => new(id, k, s, f, s.ToString());

    [Fact]
    public void An_install_moves_forward_and_fractions_stay_in_range()
    {
        var l = new OperationLedger();
        var t = l.Begin(Id, OpKind.Install, "Starting")!;
        Assert.Equal((OpStage.Queued, null), (l[Id]!.Stage, l[Id]!.Fraction));
        Assert.True(l.Progress(t, P(OpStage.Downloading, 0.4)));
        Assert.False(l.Progress(t, P(OpStage.Downloading, 0.2)));          // never backwards
        Assert.True(l.Progress(t, P(OpStage.Downloading, 7)));
        Assert.Equal(1, l[Id]!.Fraction);
        Assert.True(l.Progress(t, P(OpStage.Checking, double.NaN)));
        Assert.Null(l[Id]!.Fraction);
        Assert.False(l.Progress(t, P(OpStage.Downloading, 0.9)));          // late
        Assert.False(l.Progress(t, P(OpStage.Verifying)));                 // nothing was installed yet
        Assert.True(l.Progress(t, P(OpStage.Installing)));
        Assert.True(l.Progress(t, P(OpStage.Verifying, 0.1)));
        Assert.False(l.Progress(t, P(OpStage.Done)));                      // the end comes from the result alone
    }

    [Fact]
    public void A_repair_checks_twice()
    {
        var l = new OperationLedger();
        var t = l.Begin(Id, OpKind.Repair, "Checking files")!;
        OpProgress R(OpStage s, double? f = null) => P(s, f, OpKind.Repair);
        Assert.True(l.Progress(t, R(OpStage.Verifying, 1)));
        Assert.True(l.Progress(t, R(OpStage.Downloading, 0)));
        Assert.False(l.Progress(t, R(OpStage.Verifying, 1)));              // the first check, reported late
        Assert.True(l.Progress(t, R(OpStage.Checking)));
        Assert.True(l.Progress(t, R(OpStage.Installing)));
        Assert.True(l.Progress(t, R(OpStage.Verifying, 0)));
        Assert.True(l.Progress(t, R(OpStage.Verifying, 0.5)));
    }

    [Fact]
    public void Reports_of_another_attempt_change_nothing()
    {
        var l = new OperationLedger();
        var seen = new List<OpSnapshot?>();
        l.Changed += (_, s) => seen.Add(s);
        var first = l.Begin(Id, OpKind.Install, "1")!;
        Assert.Null(l.Begin(Id, OpKind.Install, "double click"));
        Assert.True(l.Finish(first));
        Assert.False(l.Finish(first));
        var second = l.Begin(Id, OpKind.Install, "2")!;
        Assert.NotEqual(first.Id, second.Id);
        Assert.False(l.Progress(first, P(OpStage.Downloading, 0.5)));
        Assert.False(l.Progress(second, P(OpStage.Downloading, 0.5, OpKind.Repair)));
        Assert.False(l.Progress(second, P(OpStage.Downloading, 0.5, id: "r4n.other")));
        Assert.Equal(OpStage.Queued, l[Id]!.Stage);
        Assert.Equal(["1", null, "2"], seen.Select(s => s?.Message));
    }

    /// <summary>The overlap of data pack 6.1: the end of one attempt must not touch the cancellation of the next.</summary>
    [Fact]
    public void Each_attempt_owns_its_cancellation()
    {
        var l = new OperationLedger();
        var a = l.Begin(Id, OpKind.Repair, "a")!;
        l.Finish(a);
        var b = l.Begin("r4n.other", OpKind.Install, "b")!;
        l.Cancel(a);                                                      // ended: nothing happens, nothing throws
        Assert.False(b.Token.IsCancellationRequested);
        l.Finish(a);
        l.Cancel(b);
        Assert.True(b.Token.IsCancellationRequested);
    }

    [Fact]
    public void Success_needs_the_pc_to_agree()
    {
        var target = Samples.Release("1.2.0");
        var there = Detection.None(Id) with { Version = target.SemVer, BundlePath = "x", Record = new("k", "HKLM", "Test", "1.2.0", "p", "u", null, null) };
        var ok = new OpResult(true, OpStage.Done, "ok");
        Assert.True(OperationLedger.Reconcile(ok, OpKind.Install, target, "Test", there).Success);
        Assert.False(OperationLedger.Reconcile(ok, OpKind.Install, target, "Test", Detection.None(Id)).Success);
        Assert.False(OperationLedger.Reconcile(ok, OpKind.Update, Samples.Release("1.3.0"), "Test", there).Success);
        Assert.False(OperationLedger.Reconcile(ok, OpKind.Uninstall, null, "Test", there).Success);
        Assert.True(OperationLedger.Reconcile(ok, OpKind.Uninstall, null, "Test", Detection.None(Id)).Success);
        var failed = new OpResult(false, OpStage.Failed, "why");
        Assert.Same(failed, OperationLedger.Reconcile(failed, OpKind.Install, target, "Test", there));
    }
}
