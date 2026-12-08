// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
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
    public void a_cross_graph_binding_reads_each_graphs_lists_within_that_graph() =>
        ListHistory.Sample(commits => Check(InferenceProfile.Owl2Rl, 32L << 20, commits, crossGraph: true).GetAwaiter().GetResult(), iter: Histories, threads: 1);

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
    /// graph. The long property found it (seed <c>8bY7K0jNzKN1</c>, shrunk to
    /// seven commits): a graph read the cell from its own statements alone,
    /// every one of which the TBox held already, so no new fact fired the
    /// rule and the merge's conclusions depended on what other graphs did.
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

    private static async Task Check(InferenceProfile profile, long historyBytes, (RdfTerm S, RdfTerm P, RdfTerm O, int G)[][] commits, bool crossGraph = false)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Dataset dataset = await CreateAsync(ct);
        InferenceBinding binding = Binding(profile, crossGraph: crossGraph);
        InferenceProjection projection = new(dataset, binding, new InferenceOptions { HistoryBytes = new ByteCount(historyBytes) });
        HashSet<(RdfTerm, RdfTerm, RdfTerm, RdfTerm?)> asserted = [];
        Random random = new(commits.Length);
        foreach ((RdfTerm S, RdfTerm P, RdfTerm O, int G)[] commit in commits)
        {
            List<(RdfTerm, RdfTerm, RdfTerm, RdfTerm?, bool)> toggles = [];
            foreach ((RdfTerm s, RdfTerm p, RdfTerm o, int g) in commit)
            {
                (RdfTerm, RdfTerm, RdfTerm, RdfTerm?) quad = (s, p, o, Graphs[g]);
                if (toggles.Any(t => (t.Item1, t.Item2, t.Item3, t.Item4).Equals(quad)))
                {
                    continue;
                }

                bool retract = asserted.Contains(quad) || (asserted.Count > 0 && random.Next(3) == 0);
                if (retract && !asserted.Contains(quad))
                {
                    quad = asserted.ElementAt(random.Next(asserted.Count));
                    if (toggles.Any(t => (t.Item1, t.Item2, t.Item3, t.Item4).Equals(quad)))
                    {
                        continue;
                    }
                }

                toggles.Add((quad.Item1, quad.Item2, quad.Item3, quad.Item4, !retract));
            }

            if (await CommitAsync(dataset, toggles, ct))
            {
                foreach ((RdfTerm s, RdfTerm p, RdfTerm o, RdfTerm? g, bool assert) in toggles)
                {
                    _ = assert ? asserted.Add((s, p, o, g)) : asserted.Remove((s, p, o, g));
                }
            }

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
                Assert.Fail($"at position {p} of {dataset.Head.Value} ({outcome}):\nmissing:\n  {string.Join("\n  ", expected.Except(actual).Order(StringComparer.Ordinal))}\nextra:\n  {string.Join("\n  ", actual.Except(expected).Order(StringComparer.Ordinal))}");
            }
        }

        Assert.Equal(InferenceReadOutcome.Behind, projection.TryRead(new Position(dataset.Head.Value + 1), out _));
    }
}
