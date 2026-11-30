// Interchange Architect. Original work by TevBenji, 2026-11. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using InterchangeArchitect.Core;
using InterchangeArchitect.Core.Design;
using Unity.Mathematics;
using Xunit;

namespace InterchangeArchitect.Tests
{
    public sealed class PlanningBudgetChecks
    {
        private static OpenEnd StreetEnd(int index)
        {
            bool west = index % 2 == 0;
            return new OpenEnd
            {
                Position = new float3(west ? -160f : 160f, 80f, 48f * (index / 2)),
                Direction = new float3(west ? 1f : -1f, 0f, 0f),
                Prefab = "Small Road", LanesIn = 1, LanesOut = 1, Width = 16f, Node = index + 1, Edge = 100 + index,
            };
        }

        private static PlanRequest Streets(int count) => new PlanRequest
        {
            Ends = Enumerable.Range(0, count).Select(StreetEnd).ToArray(),
            Boundary = new[] { new float2(-200f, -80f), new float2(200f, -80f), new float2(200f, 520f), new float2(-200f, 520f) },
        };

        [Fact]
        public async Task AStalledWorkerFinishesExactlyTheAllowedCandidates()
        {
            var search = new LargeSiteSearch(CancellationToken.None, 3);
            var site = new Site(Streets(2).WithLargeSearch(search));
            var visited = new List<int>();
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var resume = new ManualResetEventSlim();
            var scheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 1);
            try
            {
                var worker = Task.Factory.StartNew(() => Assert.Throws<LargeSiteSearch.BudgetExhaustedException>(() =>
                    site.ForCandidates(4, CancellationToken.None, index =>
                    {
                        if (index == 0) { entered.SetResult(true); resume.Wait(); }
                        visited.Add(index);
                    })), CancellationToken.None, TaskCreationOptions.None, scheduler.ExclusiveScheduler);
                await Task.WhenAny(entered.Task, worker);
                resume.Set();
                await worker;
            }
            finally { resume.Set(); scheduler.Complete(); }
            Assert.Equal(new[] { 0, 1, 2 }, visited);
            Assert.Equal(0, search.Remaining);
        }

        [Fact]
        public async Task ARepeatedTwentyEndPlanHasTheSameGeometryAndReasons()
        {
            var request = Streets(20);
            var first = Planner.Plan(request, CancellationToken.None);
            var scheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 1);
            InterchangePlan second;
            try
            {
                second = await Task.Factory.StartNew(() => Planner.Plan(request, CancellationToken.None),
                    CancellationToken.None, TaskCreationOptions.None, scheduler.ExclusiveScheduler);
            }
            finally { scheduler.Complete(); }
            Assert.True(first.Buildable, first.SummaryLine);
            Assert.Empty(Rules.Check(request, first));
            Assert.Equal(first.DesignKey, second.DesignKey);
            Assert.Equal(first.SummaryLine, second.SummaryLine);
            Assert.Equal(first.Messages, second.Messages);
            Assert.Equal(first.Unconnected.Select(end => (end.End, end.Reason)), second.Unconnected.Select(end => (end.End, end.Reason)));
            Assert.Equal(first.Movements.Select(turn => (turn.From, turn.To)), second.Movements.Select(turn => (turn.From, turn.To)));
            Assert.Equal(first.Pieces.Select(piece => (piece.Role, piece.Lanes, piece.StartJoint, piece.EndJoint,
                    piece.Start, piece.StartControl, piece.EndControl, piece.End)),
                second.Pieces.Select(piece => (piece.Role, piece.Lanes, piece.StartJoint, piece.EndJoint,
                    piece.Start, piece.StartControl, piece.EndControl, piece.End)));
        }

        [Fact]
        public void FrameSizeAndRebuildRetriesSpendTheOriginalAllowance()
        {
            var original = Streets(20);
            original.Ends[0].Back = StreetEnd(0);
            var search = new LargeSiteSearch(CancellationToken.None, 3);
            var request = original.WithLargeSearch(search);
            var rebuilt = request.OnFrame(1).At(0f, true).Back();
            Assert.NotNull(rebuilt);
            foreach (var retry in new[] { request.OnFrame(1), request.At(0f, true), rebuilt })
                new Site(retry).ForCandidates(1, CancellationToken.None, _ => { });
            Assert.Throws<LargeSiteSearch.BudgetExhaustedException>(() => search.Spend());
            Assert.Null(original.LargeSearch);
        }

        [Fact]
        public void ExhaustionReturnsTheEarlierCheckedStreet()
        {
            var request = Streets(20);
            var street = Planner.Plan(Streets(2), CancellationToken.None);
            Assert.True(street.Buildable, street.SummaryLine);
            for (int index = 2; index < request.Ends.Length; index++)
                street.Unconnected.Add(new UnconnectedEnd { End = index, Reason = "This end is outside the checked connection." });
            Assert.Empty(Rules.Check(request, street));
            var search = new LargeSiteSearch(CancellationToken.None, 0);
            search.Remember(street, request);

            var returned = Planner.PlanLarge(request, search);
            Assert.Same(street, returned);
            Assert.Contains(returned.Messages, message => message.Contains("search budget"));
            Assert.Empty(Rules.Check(request, returned));
        }

        [Fact]
        public void AnEmptyBudgetExplainsEveryUnconnectedEnd()
        {
            var request = Streets(20);
            var plan = Planner.PlanLarge(request, new LargeSiteSearch(CancellationToken.None, 0));
            Assert.Empty(plan.Pieces);
            Assert.Equal(Enumerable.Range(0, request.Ends.Length), plan.Unconnected.Select(end => end.End));
            Assert.All(plan.Unconnected, end => Assert.False(string.IsNullOrWhiteSpace(end.Reason)));
        }

        [Fact]
        public void CallerCancellationTakesPrecedenceOverBudgetExhaustion()
        {
            using var cancellation = new CancellationTokenSource();
            var empty = new LargeSiteSearch(cancellation.Token, 0);
            cancellation.Cancel();
            var request = Streets(20);
            var stopped = Assert.ThrowsAny<OperationCanceledException>(() => empty.Spend());
            Assert.Equal(cancellation.Token, stopped.CancellationToken);
            stopped = Assert.ThrowsAny<OperationCanceledException>(() => Planner.PlanLarge(request, empty));
            Assert.Equal(cancellation.Token, stopped.CancellationToken);
            stopped = Assert.ThrowsAny<OperationCanceledException>(() => Planner.Plan(request, cancellation.Token));
            Assert.Equal(cancellation.Token, stopped.CancellationToken);
        }
    }
}
