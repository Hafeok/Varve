// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Varve.Rdf;
using Varve.Shacl.Store;
using Varve.Shacl.Store.Model;
using Varve.Store;
using Varve.Store.Log;

namespace Varve.Learn;

/// <summary>
/// A dataset whose schema is REC 4 (chapter 3): REC in the graph
/// <c>:rec</c>, bound as a reject shapes binding over the default graph.
/// Compiled into the samples that set <c>VarveLearnRec</c>.
/// </summary>
internal static class Gated
{
    /// <summary>The graph REC 4 is loaded into.</summary>
    internal static RdfTerm Rec { get; } = RdfTerm.Iri("https://example.org/learn/rec"u8);

    /// <summary>A new dataset in memory, gated by REC 4's shapes, with REC 4 loaded into <see cref="Rec"/>.</summary>
    internal static async ValueTask<Dataset> CreateAsync(TimeProvider clock)
    {
        RdfTerm rec = Rec;

        // region: gate
        ShapesBinding binding = new(
            RdfTerm.Iri("https://example.org/learn/rec-binding"u8),
            rec,
            GraphScope.Of([], [], DefaultGraphAccess.Included),
            ValidationMode.Reject)
        {
            SubClassOfInShapesGraph = true,
        };
        ShapesGate gate = new([binding]);

        Dataset dataset = await Dataset.CreateAsync(
            new MemoryStorage(),
            new DatasetId(Guid.NewGuid()),
            new DatasetOptions { Clock = clock, Validators = [gate] });
        // endregion: gate

        // region: load-rec
        string[] recFiles = ["rec.ttl", "Brick+patches.ttl", "recimports.ttl", "composition.ttl"];
        CommitResult vocabulary = await Load.TurtleIntoAsync(
            dataset, rec, [.. recFiles.Select(file => Path.Combine(AppContext.BaseDirectory, "rec", file))]);
        // endregion: load-rec

        if (vocabulary.Outcome != CommitOutcome.Committed)
        {
            await dataset.DisposeAsync();
            throw new InvalidDataException("REC 4: " + vocabulary.Outcome + " " + vocabulary.Reason);
        }

        return dataset;
    }

    /// <summary>Loads the slice's or the portfolio's TriG files, each as one commit through the gate, and throws on any refused.</summary>
    internal static async ValueTask LoadAsync(Dataset dataset, params string[] files)
    {
        foreach (string file in files)
        {
            CommitResult loaded = await Load.TriGAsync(dataset, Path.Combine(AppContext.BaseDirectory, "data", file));
            if (loaded.Outcome != CommitOutcome.Committed)
            {
                throw new InvalidDataException(file + ": " + loaded.Outcome + " " + loaded.Reason);
            }
        }
    }

    /// <summary>
    /// Prints the section <c>vocabulary</c>: how many statements the graph
    /// <see cref="Rec"/> holds, and the SHA-256 of their canonical N-Quads
    /// (RDFC-1.0) as triples. A sample's state leaves that graph out (ADR
    /// 0249, as amended on 2026-11-25); <c>Varve.Learn.Tests</c> recomputes the
    /// hash from the pinned REC files, so the state and the pinned files are
    /// together the whole dataset.
    /// </summary>
    internal static void ShowVocabulary(Dataset dataset)
    {
        using DatasetView head = dataset.Pin();
        InMemoryDatasetBuilder graph = new();
        int statements = 0;
        if (head.TryInternalise(Rec, out TermHandle rec))
        {
            using IQuadCursor quads = head.Match(TermHandle.None, TermHandle.None, TermHandle.None, GraphPattern.Named(rec));
            while (quads.MoveNext())
            {
                Quad quad = quads.Current;
                head.TryExternalise(quad.Subject, out RdfTerm? s);
                head.TryExternalise(quad.Predicate, out RdfTerm? p);
                head.TryExternalise(quad.Object, out RdfTerm? o);
                graph.Add(s!, p!, o!);
                statements++;
            }
        }

        byte[] canonical = RdfCanonicaliser.Canonicalise(graph.ToDataset()).NQuads.ToArray();
        Show.Section("vocabulary");
        Console.WriteLine("the graph :rec holds " + statements.ToString(System.Globalization.CultureInfo.InvariantCulture) + " statements");
        Console.WriteLine("SHA-256 of their canonical N-Quads: " + Convert.ToHexStringLower(SHA256.HashData(canonical)));
    }
}
