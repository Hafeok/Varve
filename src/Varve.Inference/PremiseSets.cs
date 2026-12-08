// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Varve.Inference.Model;
using Varve.Rdf;

namespace Varve.Inference;

/// <summary>
/// The minimal premise sets of a cross-graph closure's facts (ADR 0190 point
/// 6): for each fact, the sets of data graphs its derivations draw on, none a
/// proper subset of another. A data graph is an index the owner assigns; the
/// empty set is a fact drawn from the TBox and the axioms alone.
/// </summary>
/// <remarks>
/// <para>
/// The closure over the data graphs' merge is computed first, by
/// <see cref="Closure"/>. The sets are then computed over it as pairs of a
/// fact and a set: an explicit fact has the set of each graph that holds
/// it, an axiom and a fact of the TBox closure beneath the empty set, and a
/// rule's instance the union of its premises' sets, one taken from each.
/// A pair is kept only when no kept pair of the same fact has a subset of
/// its set, and a pair kept drops those it absorbs: the positive Boolean
/// provenance semiring over graphs. The sets are subsets of the data
/// graphs, so the computation ends.
/// </para>
/// <para>
/// A premise used twice in one instance takes the same set both times: a
/// union of two of its sets is never smaller than either.
/// </para>
/// </remarks>
[Contract(typeof(TheInferenceProjection.PlacedByPremiseSets), Role = "each fact's minimal premise sets, over a cross-graph closure")]
public sealed class PremiseSets
{
    private const int Empty = 0;

    private readonly Closure _closure;
    private readonly List<int[]> _sets = [[]];
    private readonly List<PremiseSet?> _views = [];
    private readonly Dictionary<SetKey, int> _ids = [];

    // A fact's sets: a set's number, or the bitwise complement of an entry in _antichains when it has more than one.
    private readonly Dictionary<Fact, int> _labels = [];
    private readonly List<List<int>?> _antichains = [];
    private readonly Stack<int> _freeAntichains = [];

    // While an update runs: each fact's sets before its first change in it.
    private Dictionary<Fact, IReadOnlyList<PremiseSet>>? _before;

    // The graphs of the pairs the last reach was for: the sets Update derives again are those holding one.
    private HashSet<int> _retracted = [];

    // What the sets hold of the closure's budget (ADR 0195 point 6): a charge per fact
    // with sets, and one per entry of a propagation's queue or a reach while it lives.
    private long _labelCharge;
    private long _workingCharge;

    // What propagation has done since the sets were made, for measuring its cost (#171): see Counts.
    private long _items;
    private long _derivations;
    private long _unions;
    private long _kept;

    /// <summary>
    /// The minimal premise sets of every fact of <paramref name="closure"/>,
    /// the closure of the data graphs' merge, each explicit fact held by the
    /// graphs <paramref name="explicitIn"/> names for it.
    /// </summary>
    public PremiseSets(Closure closure, IEnumerable<(Fact Fact, DataGraphIndex Graph)> explicitIn)
    {
        ArgumentNullException.ThrowIfNull(closure);
        ArgumentNullException.ThrowIfNull(explicitIn);
        _closure = closure;
        _ids[new SetKey([])] = Empty;

        Queue<(Fact Fact, int Set)> work = new();
        foreach (Fact axiom in closure.Program.Axioms)
        {
            Offer(axiom, Empty, work);
        }

        foreach ((Fact fact, DataGraphIndex graph) in explicitIn)
        {
            if (graph.Value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(explicitIn), graph.Value, "A data graph's index is not negative.");
            }

            Offer(fact, Intern([graph.Value]), work);
        }

        Propagate(work);
        GiveAllWorking();
    }

    /// <summary>The facts with sets: every fact of the closure the data graphs' merge draws on, the TBox closure beneath excluded.</summary>
    public QuadCount Count => new(_labels.Count);

    /// <summary>
    /// A fact's minimal premise sets; a single empty set for a fact of the TBox closure beneath or an axiom,
    /// and none for a fact the closure does not hold.
    /// </summary>
    public IReadOnlyList<PremiseSet> Of(Fact fact)
    {
        if (_closure.Beneath is { } tbox && tbox.Contains(fact))
        {
            return [View(Empty)];
        }

        return _labels.TryGetValue(fact, out int label) ? Of(label) : [];
    }

    private List<PremiseSet> Of(int label)
    {
        if (label >= 0)
        {
            return [View(label)];
        }

        List<PremiseSet> sets = [];
        foreach (int set in _antichains[~label]!)
        {
            sets.Add(View(set));
        }

        return sets;
    }

    /// <summary>
    /// The distinct premise sets of two or more graphs that some fact has as
    /// a minimal set: the reserved graphs a cross-graph binding places rows
    /// in (ADR 0190 point 6), reported on readiness as <c>premiseSets</c>.
    /// </summary>
    public IReadOnlyCollection<PremiseSet> CrossGraph()
    {
        HashSet<int> used = [];
        foreach (int label in _labels.Values)
        {
            if (label >= 0)
            {
                used.Add(label);
                continue;
            }

            foreach (int set in _antichains[~label]!)
            {
                used.Add(set);
            }
        }

        List<PremiseSet> sets = [];
        foreach (int set in used)
        {
            if (_sets[set].Length >= 2)
            {
                sets.Add(View(set));
            }
        }

        return sets;
    }

    /// <summary>
    /// The facts whose sets a retraction may change: the facts of the
    /// explicit pairs <paramref name="removed"/>, and every fact an instance
    /// over the closure derives from one of them, transitively, that has a
    /// set holding a graph of a removed pair and is not held explicitly in
    /// that set's one graph after the commit, as <paramref name="heldAfter"/>
    /// answers. Called before the closure applies the retraction, over the
    /// closure as it was.
    /// </summary>
    /// <remarks>
    /// A set drawn through a removed pair of graph g holds g, since a set
    /// only grows by union along a derivation: a fact with no set holding a
    /// removed pair's graph keeps every set it has, and the reach stops
    /// there. So does it at a fact held explicitly in g after the commit:
    /// {g} is its set, and absorbs every other holding g.
    /// </remarks>
    public IReadOnlySet<Fact> Reach(IEnumerable<(Fact Fact, DataGraphIndex Graph)> removed, Func<Fact, DataGraphIndex, bool> heldAfter)
    {
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(heldAfter);
        HashSet<Fact> reached = [];
        HashSet<int> graphs = [];
        _retracted = graphs;
        Queue<Fact> work = new();
        foreach ((Fact fact, DataGraphIndex graph) in removed)
        {
            graphs.Add(graph.Value);
            if (!IsBeneath(fact) && !reached.Contains(fact))
            {
                TakeWorking();
                reached.Add(fact);
                work.Enqueue(fact);
            }
        }

        List<Instance> instances = [];
        while (work.TryDequeue(out Fact fact))
        {
            foreach (Rule rule in _closure.Program.Rules)
            {
                instances.Clear();
                rule.Derivations(fact, _closure.Facts, instances);
                foreach (Instance instance in instances)
                {
                    if (!IsBeneath(instance.Head) && !reached.Contains(instance.Head) && AtRisk(instance.Head, graphs, heldAfter))
                    {
                        TakeWorking();
                        reached.Add(instance.Head);
                        work.Enqueue(instance.Head);
                    }
                }
            }
        }

        return reached;
    }

    /// <summary>Whether a set of a fact's may go: one holding a removed pair's graph, unless it is that one graph's and the fact stays explicit there.</summary>
    private bool AtRisk(in Fact fact, HashSet<int> graphs, Func<Fact, DataGraphIndex, bool> heldAfter)
    {
        if (!_labels.TryGetValue(fact, out int label))
        {
            return false;
        }

        if (label >= 0)
        {
            return AtRisk(fact, _sets[label], graphs, heldAfter);
        }

        foreach (int set in _antichains[~label]!)
        {
            if (AtRisk(fact, _sets[set], graphs, heldAfter))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AtRisk(in Fact fact, int[] set, HashSet<int> graphs, Func<Fact, DataGraphIndex, bool> heldAfter) =>
        Holds(set, graphs) && !(set.Length == 1 && heldAfter(fact, new DataGraphIndex(set[0])));

    /// <summary>Whether an instance over the closure derives <paramref name="fact"/> from premises each with a set within <paramref name="set"/>.</summary>
    private bool Confirmed(in Fact fact, int[] set)
    {
        foreach (Rule rule in _closure.Program.Rules)
        {
            if (rule is ListRule && _closure.Facts.Lists is { IsPerGraph: true } lists)
            {
                // Each instance in turn, its cells drawn through one graph that reads them all.
                List<Fact[]> instances = [];
                rule.Instances(fact, _closure.Facts, instances);
                foreach (Fact[] premises in instances)
                {
                    if (WithinReading(premises, fact, set, lists))
                    {
                        return true;
                    }
                }

                continue;
            }

            Fact head = fact;
            if (rule.Proves(fact, _closure.Facts, premise => premise != head && Within(premise, set), premises: null))
            {
                return true;
            }
        }

        return false;
    }

    private bool WithinReading(Fact[] premises, in Fact head, int[] set, AssertedLists lists)
    {
        List<Fact> cells = [];
        foreach (Fact premise in premises)
        {
            if (lists.IsCellStatement(premise))
            {
                cells.Add(premise);
            }
            else if (premise != head && !Within(premise, set))
            {
                return false;
            }
        }

        if (cells.Count == 0)
        {
            return true;
        }

        List<int> readers = [];
        lists.ReadersOf(cells, readers);
        foreach (int reader in readers)
        {
            if (reader < 0 || Array.IndexOf(set, reader) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a fact has a set within <paramref name="set"/>: always for one of the TBox closure beneath.</summary>
    private bool Within(in Fact fact, int[] set)
    {
        if (IsBeneath(fact))
        {
            return true;
        }

        if (!_labels.TryGetValue(fact, out int label))
        {
            return false;
        }

        foreach (int held in Ids(label))
        {
            if (Subset(_sets[held], set))
            {
                return true;
            }
        }

        return false;
    }

    private List<int> Ids(int label) => label >= 0 ? [label] : [.. _antichains[~label]!];

    /// <summary>Gives a fact the sets <paramref name="kept"/> in place of those <paramref name="label"/> named; none takes its label away.</summary>
    private void Relabel(in Fact fact, int label, List<int> kept)
    {
        if (label < 0)
        {
            _antichains[~label] = null;
            _freeAntichains.Push(~label);
        }

        if (kept.Count == 0)
        {
            _labels.Remove(fact);
            GiveLabel();
        }
        else if (kept.Count == 1)
        {
            _labels[fact] = kept[0];
        }
        else
        {
            int slot = _freeAntichains.Count > 0 ? _freeAntichains.Pop() : Grow();
            _antichains[slot] = kept;
            _labels[fact] = ~slot;
        }
    }

    private static bool Same(IReadOnlyList<PremiseSet> a, IReadOnlyList<PremiseSet> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (PremiseSet x in a)
        {
            bool found = false;
            foreach (PremiseSet y in b)
            {
                // Sets are interned: equal members, the same view.
                found |= ReferenceEquals(x, y);
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Holds(int[] set, HashSet<int> graphs)
    {
        foreach (int graph in set)
        {
            if (graphs.Contains(graph))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Brings the sets in line with the closure after a commit, the closure
    /// having applied it: <paramref name="affected"/>, what
    /// <see cref="Reach"/> found for the same commit before, have their sets
    /// confirmed again; <paramref name="held"/> holds every explicit pair of
    /// an affected fact and every pair asserted. A fact the closure no longer
    /// holds has no sets. Answers each fact whose sets changed, with its sets
    /// before.
    /// </summary>
    /// <remarks>
    /// A set holding no graph of a retracted pair was drawn through none, so
    /// it stands. A set holding one is confirmed by an instance whose premises
    /// each have a set within it, to a fixpoint, so that a premise is
    /// confirmed before its head; such an instance gives the set itself,
    /// since none smaller was derivable. Only a fact left with a set not
    /// confirmed is derived again from every instance, since a larger set it
    /// absorbed may now be minimal; what that gives, and the pairs asserted,
    /// propagate as a computation from scratch does.
    /// </remarks>
    public IReadOnlyDictionary<Fact, IReadOnlyList<PremiseSet>> Update(IReadOnlySet<Fact> affected, IEnumerable<(Fact Fact, DataGraphIndex Graph)> held) =>
        Update(affected, held, []);

    /// <summary>
    /// As <see cref="Update(IReadOnlySet{Fact}, IEnumerable{ValueTuple{Fact, DataGraphIndex}})"/>,
    /// and propagates again from each pair of <paramref name="spread"/>
    /// whether or not its set is new: the cells of a list a cross-graph merge
    /// now reads differently, whose statements kept their sets while the
    /// instances over them came (ADR 0197, amended 2026-11-26).
    /// </summary>
    public IReadOnlyDictionary<Fact, IReadOnlyList<PremiseSet>> Update(IReadOnlySet<Fact> affected, IEnumerable<(Fact Fact, DataGraphIndex Graph)> held, IEnumerable<(Fact Fact, DataGraphIndex Graph)> spread)
    {
        ArgumentNullException.ThrowIfNull(affected);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(spread);
        _before = [];
        try
        {
            // A set holding no retracted graph was drawn through no retracted
            // pair: it stands, and absorbs what it absorbed. Only a set holding
            // one is at risk, and is confirmed again or dropped.
            Queue<(Fact Fact, int Set)> work = new();
            List<(Fact Fact, int Set)> risked = [];
            foreach (Fact fact in affected)
            {
                if (!_labels.TryGetValue(fact, out int label))
                {
                    continue;
                }

                _before[fact] = Of(label);
                List<int> kept = [];
                foreach (int set in Ids(label))
                {
                    if (Holds(_sets[set], _retracted) && _closure.Facts.Contains(fact))
                    {
                        risked.Add((fact, set));
                    }
                    else if (_closure.Facts.Contains(fact))
                    {
                        kept.Add(set);
                    }
                }

                Relabel(fact, label, kept);
            }

            foreach ((Fact fact, DataGraphIndex graph) in held)
            {
                if (graph.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(held), graph.Value, "A data graph's index is not negative.");
                }

                Offer(fact, Intern([graph.Value]), work);
            }

            foreach ((Fact fact, DataGraphIndex graph) in spread)
            {
                int set = Intern([graph.Value]);
                if (Has(fact, set))
                {
                    // Held already: offered again all the same, so that the instances over it now are found.
                    TakeWorking();
                    work.Enqueue((fact, set));
                }
                else
                {
                    Offer(fact, set, work);
                }
            }

            // Confirm each risked set by an instance whose premises each have a set
            // within it, to a fixpoint, so a premise is confirmed before its head.
            // Such an instance gives the set itself: none smaller was derivable.
            HashSet<Fact> axioms = [.. _closure.Program.Axioms];
            Queue<(Fact Fact, int Set)> quiet = new();
            bool progress = true;
            while (progress && risked.Count > 0)
            {
                progress = false;
                for (int i = risked.Count - 1; i >= 0; i--)
                {
                    (Fact fact, int set) = risked[i];
                    if (Has(fact, set) || (set == Empty && axioms.Contains(fact)) || Confirmed(fact, _sets[set]))
                    {
                        Offer(fact, set, quiet);
                        risked.RemoveAt(i);
                        progress = true;
                    }
                }
            }

            // A fact with a set not confirmed may now have larger minimal sets:
            // derived again from every instance, and propagated.
            HashSet<Fact> rescan = [];
            foreach ((Fact fact, int _) in risked)
            {
                rescan.Add(fact);
            }

            List<Fact[]> instances = [];
            List<int> products = [];
            foreach (Fact fact in rescan)
            {
                if (axioms.Contains(fact))
                {
                    Offer(fact, Empty, work);
                }

                foreach (Rule rule in _closure.Program.Rules)
                {
                    instances.Clear();
                    rule.Instances(fact, _closure.Facts, instances);
                    foreach (Fact[] premises in instances)
                    {
                        products.Clear();
                        ProductOf(premises, default, [], products, rule is ListRule);
                        foreach (int set in products)
                        {
                            Offer(fact, set, work);
                        }
                    }
                }
            }

            Propagate(work);

            // Only what changed: a fact derived again with the sets it had is no change.
            Dictionary<Fact, IReadOnlyList<PremiseSet>> changed = [];
            foreach ((Fact fact, IReadOnlyList<PremiseSet> was) in _before)
            {
                if (!Same(was, Of(fact)))
                {
                    changed[fact] = was;
                }
            }

            return changed;
        }
        finally
        {
            // The reach's entries and the propagation's are done with, however the update ended.
            GiveAllWorking();
            _before = null;
        }
    }

    private void Propagate(Queue<(Fact Fact, int Set)> work)
    {
        List<Instance> instances = [];
        List<int> products = [];
        while (work.TryDequeue(out (Fact Fact, int Set) item))
        {
            GiveWorking(1);
            if (!Has(item.Fact, item.Set))
            {
                // Absorbed since it was offered: what it would give, the set that absorbed it gives with less.
                continue;
            }

            _items++;
            foreach (Rule rule in _closure.Program.Rules)
            {
                instances.Clear();
                rule.Derivations(item.Fact, _closure.Facts, instances);
                _derivations += instances.Count;
                foreach (Instance instance in instances)
                {
                    if (IsBeneath(instance.Head))
                    {
                        continue;
                    }

                    products.Clear();
                    ProductOf(instance.Premises, item.Fact, _sets[item.Set], products, rule is ListRule);
                    _unions += products.Count;
                    foreach (int set in products)
                    {
                        Offer(instance.Head, set, work);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The sets <paramref name="clash"/> is drawn through, one union for each
    /// choice of a set of each premise; for a check over a list, the list's
    /// cells drawn through a graph that reads them all, as for a list rule's
    /// instance. What the clash is placed by.
    /// </summary>
    public IReadOnlyList<PremiseSet> SetsOfInstance(Clash clash)
    {
        ArgumentNullException.ThrowIfNull(clash);
        bool readsLists = false;
        foreach (Check check in _closure.Program.Checks)
        {
            readsLists |= check.ReadsLists && check.Iri.Equals(clash.Rule);
        }

        List<int> products = [];
        ProductOf([.. clash.Premises], default, [], products, readsLists);
        List<PremiseSet> sets = [];
        foreach (int set in products)
        {
            sets.Add(View(set));
        }

        return sets;
    }

    /// <summary>
    /// Every union of one set from each premise, <paramref name="anchor"/>
    /// taking <paramref name="sofar"/>'s part already. Under a cross-graph
    /// merge an instance's list cells are drawn through a graph that reads
    /// them all, {g}, or none for the TBox's reading, never through the sets
    /// of the statements as such: another graph that asserts the same
    /// statements and does not read them as that list gives the instance
    /// nothing (ADR 0197, amended 2026-11-26).
    /// </summary>
    private void ProductOf(Fact[] premises, in Fact anchor, int[] sofar, List<int> into, bool readsLists)
    {
        // Only an instance of a rule or check over a list draws its cells through a reading; any other
        // rule's instance draws an rdf:first or rdf:rest statement through that statement's own sets.
        if (!readsLists || _closure.Facts.Lists is not { IsPerGraph: true } lists)
        {
            Product(premises, 0, anchor, sofar, into);
            return;
        }

        List<Fact>? cells = null;
        List<Fact> others = [];
        foreach (Fact premise in premises)
        {
            if (lists.IsCellStatement(premise))
            {
                (cells ??= []).Add(premise);
            }
            else
            {
                others.Add(premise);
            }
        }

        if (cells is null)
        {
            Product(premises, 0, anchor, sofar, into);
            return;
        }

        // An anchor among the cells takes its part from the reading, not from its own set.
        int[] start = cells.Contains(anchor) ? [] : sofar;
        Fact[] rest = [.. others];
        List<int> readers = [];
        lists.ReadersOf(cells, readers);
        foreach (int reader in readers)
        {
            Product(rest, 0, anchor, reader < 0 ? start : Union(start, [reader]), into);
        }
    }

    /// <summary>Every union of one set from each premise, <paramref name="anchor"/> taking <paramref name="sofar"/>'s part already.</summary>
    private void Product(Fact[] premises, int at, in Fact anchor, int[] sofar, List<int> into)
    {
        if (at == premises.Length)
        {
            into.Add(Intern(sofar));
            return;
        }

        Fact premise = premises[at];
        if (premise == anchor || IsBeneath(premise))
        {
            Product(premises, at + 1, anchor, sofar, into);
            return;
        }

        if (!_labels.TryGetValue(premise, out int label))
        {
            // A premise with no set yet: the instance gives nothing until it has one, and is found again then.
            return;
        }

        if (label >= 0)
        {
            Product(premises, at + 1, anchor, Union(sofar, _sets[label]), into);
            return;
        }

        foreach (int set in _antichains[~label]!.ToArray())
        {
            Product(premises, at + 1, anchor, Union(sofar, _sets[set]), into);
        }
    }

    private PremiseSet View(int set)
    {
        while (_views.Count <= set)
        {
            _views.Add(null);
        }

        return _views[set] ??= new PremiseSet(_sets[set]);
    }

    private bool IsBeneath(in Fact fact) => _closure.Beneath is { } tbox && tbox.Contains(fact);

    private bool Has(in Fact fact, int set)
    {
        if (!_labels.TryGetValue(fact, out int label))
        {
            return false;
        }

        return label >= 0 ? label == set : _antichains[~label]!.Contains(set);
    }

    /// <summary>Keeps (fact, set) unless a set the fact has is a subset of it, dropping the sets it absorbs; queues it when kept.</summary>
    private void Offer(in Fact fact, int set, Queue<(Fact Fact, int Set)> work)
    {
        if (IsBeneath(fact) || Has(fact, set))
        {
            return;
        }

        if (_before is not null && !_before.ContainsKey(fact))
        {
            // Recorded before any change; an offer absorbed changes nothing, which recording here allows.
            _before[fact] = Of(fact);
        }

        if (!_labels.TryGetValue(fact, out int label))
        {
            TakeLabel();
            TakeWorking();
            _labels[fact] = set;
            _kept++;
            work.Enqueue((fact, set));
            return;
        }

        int[] offered = _sets[set];
        if (label >= 0)
        {
            if (Subset(_sets[label], offered))
            {
                return;
            }

            if (Subset(offered, _sets[label]))
            {
                _labels[fact] = set;
            }
            else
            {
                int slot = _freeAntichains.Count > 0 ? _freeAntichains.Pop() : Grow();
                _antichains[slot] = [label, set];
                _labels[fact] = ~slot;
            }

            TakeWorking();
            _kept++;
            work.Enqueue((fact, set));
            return;
        }

        List<int> antichain = _antichains[~label]!;
        foreach (int held in antichain)
        {
            if (Subset(_sets[held], offered))
            {
                return;
            }
        }

        antichain.RemoveAll(held => Subset(offered, _sets[held]));
        antichain.Add(set);
        if (antichain.Count == 1)
        {
            _antichains[~label] = null;
            _freeAntichains.Push(~label);
            _labels[fact] = set;
        }

        TakeWorking();
        _kept++;
        work.Enqueue((fact, set));
    }

    /// <summary>
    /// What propagation has done since the sets were made: the (fact, set)
    /// pairs taken from its queue, the rule instances found for them, the
    /// unions of their premises' sets formed, and the offers kept, the rest
    /// absorbed by a subset the fact already had (#171).
    /// </summary>
    internal PropagationCounts Counts => new(_items, _derivations, _unions, _kept);

    /// <summary>Gives back to the closure's budget everything the sets took: their owner is dropping them.</summary>
    public void Release()
    {
        _closure.Facts.Budget?.Give(new MemoryAmount(_labelCharge + _workingCharge));
        _labelCharge = 0;
        _workingCharge = 0;
    }

    private void TakeLabel()
    {
        if (_closure.Facts.Budget is { } budget)
        {
            budget.Take(budget.Costs.PerLabel);
            _labelCharge += budget.Costs.PerLabel.Value;
        }
    }

    private void GiveLabel()
    {
        if (_closure.Facts.Budget is { } budget)
        {
            budget.Give(budget.Costs.PerLabel);
            _labelCharge -= budget.Costs.PerLabel.Value;
        }
    }

    private void TakeWorking()
    {
        if (_closure.Facts.Budget is { } budget)
        {
            budget.Take(budget.Costs.PerWorkingEntry);
            _workingCharge += budget.Costs.PerWorkingEntry.Value;
        }
    }

    /// <summary>Gives back <paramref name="entries"/> working entries' charge, or all of it when the pass is done.</summary>
    private void GiveWorking(int entries)
    {
        if (_closure.Facts.Budget is { } budget && _workingCharge > 0)
        {
            long bytes = Math.Min(_workingCharge, entries * budget.Costs.PerWorkingEntry.Value);
            budget.Give(new MemoryAmount(bytes));
            _workingCharge -= bytes;
        }
    }

    private void GiveAllWorking() => GiveWorking(int.MaxValue);

    private int Grow()
    {
        _antichains.Add(null);
        return _antichains.Count - 1;
    }

    private int Intern(int[] set)
    {
        SetKey key = new(set);
        if (!_ids.TryGetValue(key, out int id))
        {
            id = _sets.Count;
            _sets.Add(set);
            _ids[key] = id;
        }

        return id;
    }

    private static int[] Union(int[] a, int[] b)
    {
        if (b.Length == 0 || ReferenceEquals(a, b))
        {
            return a;
        }

        if (a.Length == 0)
        {
            return b;
        }

        List<int> union = new(a.Length + b.Length);
        int i = 0, j = 0;
        while (i < a.Length || j < b.Length)
        {
            if (j == b.Length || (i < a.Length && a[i] < b[j]))
            {
                union.Add(a[i++]);
            }
            else if (i == a.Length || b[j] < a[i])
            {
                union.Add(b[j++]);
            }
            else
            {
                union.Add(a[i++]);
                j++;
            }
        }

        return [.. union];
    }

    /// <summary>Whether sorted <paramref name="small"/> is a subset of sorted <paramref name="large"/>.</summary>
    private static bool Subset(int[] small, int[] large)
    {
        int j = 0;
        foreach (int item in small)
        {
            while (j < large.Length && large[j] < item)
            {
                j++;
            }

            if (j == large.Length || large[j] != item)
            {
                return false;
            }

            j++;
        }

        return true;
    }

    /// <summary>A set of graph indices as a dictionary key, by its members.</summary>
    private readonly struct SetKey(int[] members) : IEquatable<SetKey>
    {
        private readonly int[] _members = members;

        public bool Equals(SetKey other) => _members.AsSpan().SequenceEqual(other._members);

        public override bool Equals(object? obj) => obj is SetKey other && Equals(other);

        public override int GetHashCode()
        {
            HashCode hash = default;
            foreach (int member in _members)
            {
                hash.Add(member);
            }

            return hash.ToHashCode();
        }
    }
}

/// <summary>What a premise sets' propagation has done (#171): <see cref="PremiseSets.Counts"/>.</summary>
/// <param name="Items">The (fact, set) pairs taken from the queue and not absorbed meanwhile.</param>
/// <param name="Derivations">The rule instances found for them.</param>
/// <param name="Unions">The unions of the premises' sets those instances formed.</param>
/// <param name="Kept">The offers kept, each queued; the rest were absorbed.</param>
internal readonly record struct PropagationCounts(long Items, long Derivations, long Unions, long Kept);
