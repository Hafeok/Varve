// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CsCheck;
using Varve.Inference.Model;
using Varve.Inference.Store.Model;
using Varve.Rdf;
using Varve.Store;
using Varve.Store.Log;
using Xunit;
using static Varve.Inference.Store.Tests.Support;

namespace Varve.Inference.Store.Tests;

/// <summary>
/// ADR 0195 point 9 over the store: after generated histories of commits to
/// the TBox graph and to several data graphs, the default graph among them,
/// with retractions, every read of the projection at every position is the
/// oracle's closure of that position: held where the history holds it, from
/// scratch below it, under every history ceiling.
/// </summary>
public class ProjectionPropertyTests
{
    private static readonly bool Long = Environment.GetEnvironmentVariable("VARVE_LONG_PROPERTIES") is not null;
    private static readonly int Histories = Long ? 200 : 20;
    private static readonly int Commits = Long ? 60 : 20;

    private static readonly RdfTerm[] Individuals = [Ex("a"), Ex("b"), Ex("c")];
    private static readonly RdfTerm[] Classes = [Ex("C1"), Ex("C2"), Ex("C3")];
    private static readonly RdfTerm[] Properties = [Ex("p1"), Ex("p2")];
    private static readonly RdfTerm Type = IriOf(RdfNs + "type");
    private static readonly RdfTerm[] Schema = [IriOf(RdfsNs + "subClassOf"), IriOf(RdfsNs + "subPropertyOf"), IriOf(RdfsNs + "domain"), IriOf(RdfsNs + "range")];
    private static readonly RdfTerm?[] Graphs = [TBox, TBox, Ex("g1"), Ex("g2"), null, Ex("other")];

    private static readonly Gen<(RdfTerm S, RdfTerm P, RdfTerm O)> Triple = Gen.Frequency(
        (5, Gen.Select(Gen.OneOfConst(Individuals), Gen.OneOfConst(Properties), Gen.OneOfConst([.. Individuals, RdfTerm.Literal("x"u8)]))),
        (4, Gen.Select(Gen.OneOfConst(Individuals), Gen.Const(Type), Gen.OneOfConst(Classes))),
        (4, Gen.Select(Gen.OneOfConst([.. Classes, .. Properties]), Gen.OneOfConst(Schema), Gen.OneOfConst([.. Classes, .. Properties]))),
        (1, Gen.Select(Gen.OneOfConst(Properties), Gen.Const(Type), Gen.OneOfConst([IriOf(OwlNs + "SymmetricProperty"), IriOf(OwlNs + "TransitiveProperty")]))));

    private static readonly Gen<(RdfTerm S, RdfTerm P, RdfTerm O, int G)[][]> History =
        Gen.Select(Triple, Gen.Int[0, Graphs.Length - 1], (t, g) => (t.S, t.P, t.O, g)).Array[1, 4].Array[Commits / 2, Commits];

    [Theory]
    [InlineData(InferenceProfile.Rdfs, 32L << 20)]
    [InlineData(InferenceProfile.Rdfs, 0L)]
    [InlineData(InferenceProfile.Rdfs, 640L)]
    [InlineData(InferenceProfile.Owl2Rl, 640L)]
    public void every_read_at_every_position_is_the_closure_of_that_position(InferenceProfile profile, long historyBytes) =>
        History.Sample(commits => Check(profile, historyBytes, commits).GetAwaiter().GetResult(), iter: Histories, threads: 1);

    /// <summary>A cross-graph binding's rows (ADR 0190 point 6), each placed by its minimal premise sets.</summary>
    [Theory]
    [InlineData(InferenceProfile.Rdfs, 32L << 20)]
    [InlineData(InferenceProfile.Rdfs, 640L)]
    [InlineData(InferenceProfile.Owl2Rl, 32L << 20)]
    public void a_cross_graph_bindings_reads_place_each_row_by_its_minimal_premise_sets(InferenceProfile profile, long historyBytes) =>
        History.Sample(commits => Check(profile, historyBytes, commits, crossGraph: true).GetAwaiter().GetResult(), iter: Histories, threads: 1);

    // Lists over a few cells, made, broken and spread across graphs: each graph reads its own with the TBox's (ADR 0197, amended 2026-11-26).
    private static readonly RdfTerm[] Cells = [Ex("l1"), Ex("l2"), Ex("l3")];
    private static readonly RdfTerm Nil = IriOf(RdfNs + "nil");

    private static readonly Gen<(RdfTerm S, RdfTerm P, RdfTerm O)> ListTriple = Gen.Frequency(
        (4, Triple),
        (3, Gen.Select(Gen.OneOfConst(Cells), Gen.Const(IriOf(RdfNs + "first")), Gen.OneOfConst(Classes))),
        (3, Gen.Select(Gen.OneOfConst(Cells), Gen.Const(IriOf(RdfNs + "rest")), Gen.OneOfConst([.. Cells, Nil]))),
        (2, Gen.Select(Gen.OneOfConst([Ex("U"), Ex("I")]), Gen.OneOfConst([IriOf(OwlNs + "unionOf"), IriOf(OwlNs + "intersectionOf")]), Gen.OneOfConst(Cells))));

    private static readonly Gen<(RdfTerm S, RdfTerm P, RdfTerm O, int G)[][]> ListHistory =
        Gen.Select(ListTriple, Gen.Int[0, Graphs.Length - 1], (t, g) => (t.S, t.P, t.O, g)).Array[1, 4].Array[Commits / 2, Commits];

    /// <summary>
    /// A cross-graph binding over histories that make, break and spread lists
    /// across data graphs and the TBox: its rows are the closure of each set
    /// of graphs with each graph's lists read from its own statements and the
    /// TBox's alone, placed by their minimal premise sets, at every position
    /// (ADR 0197, amended 2026-11-26).
    /// </summary>
    [Fact]
    public void a_cross_graph_binding_reads_each_graphs_lists_within_that_graph()
    {
        // The slowest sample is reported, not held (run with -diagnostics to see it).
        double slowest = 0;
        ListHistory.Sample(
            commits =>
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                Check(InferenceProfile.Owl2Rl, 32L << 20, commits, crossGraph: true).GetAwaiter().GetResult();
                slowest = Math.Max(slowest, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            },
            iter: Histories,
            threads: 1);
        TestContext.Current.SendDiagnosticMessage($"{Histories} histories of up to {Commits} commits; the slowest sample took {slowest:F0} ms");
    }

    /// <summary>
    /// A conclusion two graphs' readings of one list both give, placed by the
    /// smaller set: when one graph's reading breaks, the conclusion stays and
    /// its sets move to what the other graph's reading gives. Only the cells
    /// of the list whose reading changed are relabelled, not every set.
    /// </summary>
    [Fact]
    public async Task a_conclusion_moves_to_another_graphs_reading_when_one_graphs_list_breaks()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest"), unionOf = IriOf(OwlNs + "unionOf");
        const int tbox = 0, g1 = 2, g2 = 3;
        (RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits =
        [
            [
                (Ex("U"), unionOf, Ex("l1"), tbox),
                (Ex("l1"), first, Ex("C1"), g1), (Ex("l1"), rest, Nil, g1),
                (Ex("l1"), first, Ex("C1"), g2), (Ex("l1"), rest, Nil, g2),
                (Ex("a"), Type, Ex("C1"), g2), (Ex("a"), Type, Ex("C1"), g1),
            ],
            [(Ex("l1"), rest, Ex("l2"), g2)],
        ];
        await Check(InferenceProfile.Owl2Rl, 32L << 20, commits, crossGraph: true);
    }

    /// <summary>
    /// An ordinary rule over a cell statement, such as <c>rdf:first</c>'s
    /// domain, draws the statement through its own sets, whatever graph
    /// reads it as a list: g1 asserts <c>rdf:first</c> of a cell only g2
    /// completes, and <c>l1 a rdf:List</c> is placed in each. Seed
    /// <c>e0ysCuNDDFw1</c> of the property above found it: only an instance
    /// of a list rule or check draws its cells through a reading.
    /// </summary>
    [Fact]
    public async Task an_ordinary_rule_over_a_cell_statement_is_placed_by_the_statements_own_graphs()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest");
        const int g1 = 2, g2 = 3;
        (RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits =
        [
            [
                (Ex("l1"), first, Ex("C1"), g1),
                (Ex("l1"), first, Ex("C1"), g2), (Ex("l1"), rest, Nil, g2),
            ],
        ];
        await Check(InferenceProfile.Owl2Rl, 32L << 20, commits, crossGraph: true);
    }

    /// <summary>
    /// A list read again in one graph while an axiom in another names it: the
    /// merge is rebuilt, and the instance over the list now read gives its
    /// conclusions the set of both graphs, though the cells' statements kept
    /// the sets they had. The long property found it (seed
    /// <c>0XAf_7s921w1</c>, shrunk to these three commits): the cells were
    /// offered again only as new pairs, so nothing propagated from them.
    /// </summary>
    [Fact]
    public async Task a_list_read_again_beside_an_axiom_in_another_graph_places_its_conclusions()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest"), intersectionOf = IriOf(OwlNs + "intersectionOf");
        RdfTerm g1 = Ex("g1"), g2 = Ex("g2");
        await CheckToggles(
        [
            [(Ex("l3"), rest, Nil, g2, true), (Ex("l3"), first, Ex("C2"), g2, true)],
            [(Ex("l3"), rest, Ex("l1"), g2, true), (Ex("I"), intersectionOf, Ex("l3"), g1, true)],
            [(Ex("l3"), rest, Ex("l1"), g2, false)],
        ]);
    }

    /// <summary>
    /// A list one graph stops reading while another starts: the default
    /// graph reads it once g2 breaks it. What was drawn through g2's reading
    /// is reached from its cells over the closure as it was, under the reading
    /// then, and placed again by the default graph's. The long property found
    /// it (seed <c>6udW7Uf8rQ-1</c>, shrunk to five commits): the merge read
    /// the new lists before the reach, so g2's cells were no cells and nothing
    /// was reached.
    /// </summary>
    [Fact]
    public async Task a_list_one_graph_stops_reading_as_another_starts_moves_its_conclusions()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest"), unionOf = IriOf(OwlNs + "unionOf");
        RdfTerm g2 = Ex("g2");
        await CheckToggles(
        [
            [(Ex("l3"), first, Ex("C1"), g2, true)],
            [(Ex("l3"), rest, Nil, g2, true)],
            [(Ex("U"), unionOf, Ex("l3"), TBox, true)],
            [(Ex("l3"), rest, Nil, null, true)],
            [(Ex("l3"), first, Ex("C3"), null, true), (Ex("l3"), first, Ex("C2"), g2, true)],
        ]);
    }

    /// <summary>
    /// Each graph of a merge reads its lists with the TBox graphs' list
    /// statements, as a data graph's own closure over the TBox's does: a
    /// second <c>rdf:rest</c> the TBox asserts leaves the list unread in every
    /// graph. The long property found it twice (seed <c>dEKWdrAmD3I1</c>,
    /// shrunk to these seven commits, and seed <c>8bY7K0jNzKN1</c>): a graph
    /// read the cell from its own statements alone, every one of which the
    /// TBox held already, so no new fact fired the rule and the merge's
    /// conclusions depended on what other graphs did.
    /// </summary>
    [Fact]
    public async Task each_graph_of_a_merge_reads_its_lists_with_the_tbox_statements()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest"), intersectionOf = IriOf(OwlNs + "intersectionOf");
        RdfTerm g1 = Ex("g1"), g2 = Ex("g2");
        await CheckToggles(
        [
            [(Ex("l3"), rest, Nil, TBox, true)],
            [(Ex("l3"), rest, Nil, g1, true)],
            [(Ex("l3"), first, Ex("C1"), g1, true)],
            [(Ex("l3"), first, Ex("C3"), g2, true)],
            [(Ex("I"), intersectionOf, Ex("l3"), TBox, true)],
            [(Ex("l3"), first, Ex("C1"), TBox, true), (Ex("l3"), rest, Ex("l1"), TBox, true)],
            [(Ex("l3"), rest, Nil, g2, true)],
        ]);
    }

    /// <summary>
    /// The default graph asserts only statements of a cell the TBox also
    /// asserts, beside a second <c>rdf:rest</c> the TBox asserts: read with
    /// the TBox's statements, as it must be, the list is unread there, and
    /// the intersection's conclusions are drawn by no graph. Seed
    /// <c>dIOMJ_4ZQI81</c> of the long property, shrunk to six commits, found
    /// the same defect as <see cref="each_graph_of_a_merge_reads_its_lists_with_the_tbox_statements"/>
    /// with the axiom in a data graph.
    /// </summary>
    [Fact]
    public async Task a_list_only_the_tbox_breaks_is_unread_in_a_graph_that_asserts_its_cells()
    {
        RdfTerm first = IriOf(RdfNs + "first"), rest = IriOf(RdfNs + "rest"), intersectionOf = IriOf(OwlNs + "intersectionOf");
        await CheckToggles(
        [
            [(Ex("l1"), rest, Nil, TBox, true)],
            [(Ex("l1"), rest, Nil, null, true)],
            [(Ex("l1"), first, Ex("C2"), TBox, true)],
            [(Ex("l1"), rest, Ex("l1"), TBox, true)],
            [(Ex("U"), intersectionOf, Ex("l1"), Ex("g1"), true)],
            [(Ex("l1"), first, Ex("C2"), null, true)],
        ]);
    }

    // A cross-graph OWL 2 RL binding over explicit commits, caught up after each, its rows checked at every position.
    private static async Task CheckToggles((RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[][] commits)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Dataset dataset = await CreateAsync(ct);
        InferenceBinding binding = Binding(InferenceProfile.Owl2Rl, crossGraph: true);
        InferenceProjection projection = new(dataset, binding, new InferenceOptions { HistoryBytes = new ByteCount(32L << 20) });
        foreach ((RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[] commit in commits)
        {
            Assert.True(await CommitAsync(dataset, commit, ct));
            await dataset.CatchUpAsync(projection, ct);
        }

        for (long p = 0; p <= dataset.Head.Value; p++)
        {
            using DatasetView view = await dataset.AsOfAsync(new Position(p), ct);
            HashSet<string> expected = ExpectedCrossGraph(view, binding);
            Assert.Equal(InferenceReadOutcome.Held, projection.TryRead(new Position(p), out InferredRows? rows));
            HashSet<string> actual = Text(rows!, view);
            Assert.True(expected.SetEquals(actual), $"at position {p}:\nmissing:\n  {string.Join("\n  ", expected.Except(actual).Order(StringComparer.Ordinal))}\nextra:\n  {string.Join("\n  ", actual.Except(expected).Order(StringComparer.Ordinal))}");
        }
    }

    /// <summary>
    /// The commits a history makes, each a set of toggles that changes the
    /// dataset: a quad not asserted is asserted, one asserted is retracted,
    /// and now and then a quad asserted before, drawn by <paramref name="random"/>,
    /// is retracted in its place. Drawn from the quads in the order they were
    /// asserted, never from a set: RdfTerm's hash is seeded per process, so a
    /// set's order, and with it a seed's history, would differ from run to
    /// run, and a failing seed would not fail again.
    /// </summary>
    internal static List<(RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[]> TogglesOf((RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits, Random random)
    {
        List<(RdfTerm, RdfTerm, RdfTerm, RdfTerm?)> order = [];
        HashSet<(RdfTerm, RdfTerm, RdfTerm, RdfTerm?)> asserted = [];
        List<(RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[]> history = [];
        foreach ((RdfTerm S, RdfTerm P, RdfTerm O, int G)[] commit in commits)
        {
            List<(RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)> toggles = [];
            foreach ((RdfTerm s, RdfTerm p, RdfTerm o, int g) in commit)
            {
                (RdfTerm, RdfTerm, RdfTerm, RdfTerm?) quad = (s, p, o, Graphs[g]);
                if (toggles.Any(t => (t.S, t.P, t.O, t.G).Equals(quad)))
                {
                    continue;
                }

                bool retract = asserted.Contains(quad) || (asserted.Count > 0 && random.Next(3) == 0);
                if (retract && !asserted.Contains(quad))
                {
                    quad = order[random.Next(order.Count)];
                    if (toggles.Any(t => (t.S, t.P, t.O, t.G).Equals(quad)))
                    {
                        continue;
                    }
                }

                toggles.Add((quad.Item1, quad.Item2, quad.Item3, quad.Item4, !retract));
            }

            if (toggles.Count == 0)
            {
                continue;
            }

            foreach ((RdfTerm s, RdfTerm p, RdfTerm o, RdfTerm? g, bool assert) in toggles)
            {
                if (assert && asserted.Add((s, p, o, g)))
                {
                    order.Add((s, p, o, g));
                }
                else if (!assert && asserted.Remove((s, p, o, g)))
                {
                    order.Remove((s, p, o, g));
                }
            }

            history.Add([.. toggles]);
        }

        return history;
    }

    // A history as text, a commit a line, for a failure to be read and replayed.
    private static string HistoryText(List<(RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[]> history)
    {
        StringBuilder text = new();
        for (int i = 0; i < history.Count; i++)
        {
            text.Append("commit ").Append(i + 1).Append(": ")
                .AppendJoin(" | ", history[i].Select(t => (t.Assert ? "+" : "-") + Name(t.S) + " " + Name(t.P) + " " + Name(t.O) + " @" + (t.G is null ? "DEFAULT" : Name(t.G))))
                .Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// A seed's history is the same in every process: the toggles of a fixed
    /// history, its random retractions among them, have the same digest in
    /// every run. Drawn from a set of quads, whose order follows RdfTerm's
    /// hash, seeded per process, it would differ in most runs.
    /// </summary>
    [Fact]
    public void a_seeds_history_is_the_same_in_every_process()
    {
        Random terms = new(7);
        (RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits = [.. Enumerable.Range(0, 40).Select(_ => Enumerable.Range(0, 3).Select(_ =>
            (Individuals[terms.Next(Individuals.Length)], Properties[terms.Next(Properties.Length)], Individuals[terms.Next(Individuals.Length)], terms.Next(Graphs.Length))).ToArray())];
        string text = HistoryText(TogglesOf(commits, new Random(commits.Length)));
        Assert.Contains("-", text, StringComparison.Ordinal);
        Assert.Equal(HistoryDigest, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    private const string HistoryDigest = "09b97dfe229d91caab3d0f5f5ebee92ad6675e898bb063e04fb519908b147b9c";

    private static async Task Check(InferenceProfile profile, long historyBytes, (RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits, bool crossGraph = false)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Dataset dataset = await CreateAsync(ct);
        InferenceBinding binding = Binding(profile, crossGraph: crossGraph);
        InferenceProjection projection = new(dataset, binding, new InferenceOptions { HistoryBytes = new ByteCount(historyBytes) });
        Random random = new(commits.Length);
        List<(RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[]> history = TogglesOf(commits, random);
        foreach ((RdfTerm S, RdfTerm P, RdfTerm O, RdfTerm? G, bool Assert)[] toggles in history)
        {
            Assert.True(await CommitAsync(dataset, toggles, ct), "a commit of toggles that change the dataset did not commit");

            // Half the time the projection keeps up commit by commit; otherwise it catches up at the end.
            if (random.Next(2) == 0)
            {
                await dataset.CatchUpAsync(projection, ct);
            }
        }

        await dataset.CatchUpAsync(projection, ct);
        Assert.Equal(dataset.Head, projection.Position);
        Assert.True(projection.HistoryHeld.Value <= historyBytes);

        for (long p = 0; p <= dataset.Head.Value; p++)
        {
            using DatasetView view = await dataset.AsOfAsync(new Position(p), ct);
            HashSet<string> expected = crossGraph ? ExpectedCrossGraph(view, binding) : Expected(view, binding);
            InferenceReadOutcome outcome = projection.TryRead(new Position(p), out InferredRows? rows);
            if (outcome == InferenceReadOutcome.FromScratch)
            {
                Assert.True(p < projection.HeldFrom.Value, $"position {p} is read from scratch at or above HeldFrom {projection.HeldFrom.Value}");
                rows = await projection.ReadFromScratchAsync(new Position(p), ct);
            }
            else
            {
                Assert.Equal(InferenceReadOutcome.Held, outcome);
            }

            HashSet<string> actual = Text(rows!, view);
            if (!expected.SetEquals(actual))
            {
                Assert.Fail($"{HistoryText(history)}at position {p} of {dataset.Head.Value} ({outcome}):\nmissing:\n  {string.Join("\n  ", expected.Except(actual).Order(StringComparer.Ordinal))}\nextra:\n  {string.Join("\n  ", actual.Except(expected).Order(StringComparer.Ordinal))}");
            }
        }

        Assert.Equal(InferenceReadOutcome.Behind, projection.TryRead(new Position(dataset.Head.Value + 1), out _));
    }
}
