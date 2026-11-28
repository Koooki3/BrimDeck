using BrimDeck.Core;

// V6 S04: a ring reading (MainWindow.SampleGlass) through the app's read budget, as the panel does it: the slot entered, the
// capture awaited through GlassReadBudget.Read, the reading completed on the panel's validity. A capture that throws (an
// allocation, an interop or device failure) gives its slot back, reaches no dispatcher, and ends the reading as one that read
// nothing (Empty), so the next reading may start at once; one still running keeps its slot until it ends.
internal static class GlassSampleReadTests
{
    internal static void Run(Action<string, bool> check)
    {
        foreach (var (name, capture) in new (string, Func<Task<double?>>)[]
        {
            ("faulted task", () => Task.FromException<double?>(new OutOfMemoryException())),
            ("synchronous throw", () => throw new System.Runtime.InteropServices.COMException("device removed", unchecked((int)0x887A0005))),
            ("worker throw", () => Task.Run(new Func<double?>(() => throw new InvalidOperationException("probe")))),
        })
        {
            var budget = new GlassReadBudget<object>();
            var panel = new object();
            var validity = new GlassSampleValidity(0);
            var ticket = validity.Begin(0, 1)!.Value;
            bool entered = budget.TryEnter(panel, ticket.Id);
            int reported = 0;
            string escaped = "nothing";
            double? reading = 1;
            try { reading = budget.Read(panel, ticket.Id, capture, _ => reported++).GetAwaiter().GetResult(); }
            catch (Exception error) { escaped = error.GetType().Name; }
            var verdict = escaped == "nothing" ? validity.Complete(ticket, 10, 1, true, reading is { } r ? (r, r) : null) : (GlassSampleValidity.Verdict?)null;
            bool idle = !validity.Reading;
            bool next = validity.Begin(20, 1) is not null;
            check($"A ring capture that fails ({name}) gives its slot back, throws nothing ({escaped}) and ends the reading as Empty ({verdict}), so the next may start",
                entered && escaped == "nothing" && reading is null && reported == 1 && budget.Running == 0 && budget.Failed == 1
                && verdict == GlassSampleValidity.Verdict.Empty && idle && next);
        }

        // Two captures still running hold both slots (a third is refused) until each ends, a failing one included.
        var shared = new GlassReadBudget<object>();
        object a = new(), b = new(), c = new();
        var slow = new TaskCompletionSource<double?>();
        var failing = new TaskCompletionSource<double?>();
        bool both = shared.TryEnter(a, 1) & shared.TryEnter(b, 1);
        var first = shared.Read(a, 1, () => slow.Task);
        var second = shared.Read(b, 1, () => failing.Task);
        bool refused = !shared.TryEnter(c, 1);
        failing.SetException(new OutOfMemoryException());
        bool secondDone = second.IsCompletedSuccessfully && second.Result is null && shared.Running == 1;
        slow.SetResult(.5);
        check($"Captures running hold their slots until they end, a failed one too (running {shared.Running})",
            both && refused && secondDone && first.Result == .5 && shared.Running == 0 && shared.Refused == 1);
    }
}
