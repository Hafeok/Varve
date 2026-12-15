// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Varve.Rdf;
using Varve.Turtle;
using Xunit;

namespace Varve.Learn.Tests;

/// <summary>
/// What holds the graph a sample's state leaves out (ADR 0249, as amended on
/// 2026-11-25). A sample that loads REC 4 into the graph <c>:rec</c> prints,
/// in its section <c>vocabulary</c>, how many statements that graph holds and
/// the SHA-256 of their canonical N-Quads, and the learn gate holds the
/// printed section to <c>expected/vocabulary.txt</c>. This test computes the
/// same from the pinned REC files, read as the samples read them, so that
/// <c>expected/state.nq</c> and the pinned files are together the whole
/// dataset.
/// </summary>
public sealed class RecVocabularyTests
{
    private static readonly Lazy<string> Expected = new(Compute);

    /// <summary>Each sample with the graph <c>:rec</c> printed it as the pinned REC files.</summary>
    [Theory]
    [MemberData(nameof(SamplesWithRec))]
    public void The_rec_graph_is_the_pinned_files(string sample)
    {
        string path = Path.Combine(LearnPaths.Samples, sample, "expected", "vocabulary.txt");
        Assert.True(File.Exists(path), sample + " loads REC 4 (VarveLearnRec) and has no expected/vocabulary.txt: its state leaves out a graph nothing checks.");
        Assert.Equal(Expected.Value, File.ReadAllText(path).ReplaceLineEndings("\n").TrimEnd('\n'));
    }

    /// <summary>Every sample whose project sets <c>VarveLearnRec</c>.</summary>
    public static TheoryData<string> SamplesWithRec() => [.. Directory.EnumerateDirectories(LearnPaths.Samples)
        .Where(d => Directory.EnumerateFiles(d, "*.csproj").Any(p => File.ReadAllText(p).Contains("<VarveLearnRec>true</VarveLearnRec>", StringComparison.Ordinal)))
        .Select(Path.GetFileName)
        .OfType<string>()
        .Order(StringComparer.Ordinal)];

    /// <summary>The section as the samples print it, from the pinned files: one RDF merge, each file's blank nodes its own.</summary>
    private static string Compute()
    {
        string tag = File.ReadAllLines(Path.Combine(LearnPaths.Samples, "rec.pin"))
            .Select(l => l.Split(':', 2))
            .Single(p => p.Length == 2 && p[0].Trim() == "tag")[1].Trim();
        string directory = Path.Combine(LearnPaths.Root, "testdata", "rec", tag);
        string[] files =
        [
            Path.Combine(directory, "rec.ttl"),
            Path.Combine(directory, "Brick+patches.ttl"),
            Path.Combine(directory, "recimports.ttl"),
            Path.Combine(LearnPaths.Root, "testdata", "rec", "gate", "composition.ttl"),
        ];
        InMemoryDatasetBuilder graph = new();
        int statements = 0;
        for (int f = 0; f < files.Length; f++)
        {
            string own = "f" + f.ToString(CultureInfo.InvariantCulture) + "-";
            RdfTerm Own(RdfTerm term) => term.Kind == RdfTermKind.BlankNode
                ? RdfTerm.BlankNode(Encoding.UTF8.GetBytes(own + Encoding.UTF8.GetString(term.Lexical)))
                : term;
            ParseResult parsed = TurtleParser.Parse(
                File.ReadAllBytes(files[f]),
                (in QuadView q) =>
                {
                    if (graph.Add(Own(q.Subject.Materialise()), q.Predicate.Materialise(), Own(q.Object.Materialise())))
                    {
                        statements++;
                    }
                },
                new TurtleOptions { Syntax = RdfSyntax.Turtle });
            Assert.True(parsed.Succeeded, files[f] + ": " + parsed.FirstError);
        }

        byte[] canonical = RdfCanonicaliser.Canonicalise(graph.ToDataset()).NQuads.ToArray();
        return "the graph :rec holds " + statements.ToString(CultureInfo.InvariantCulture) + " statements\n"
            + "SHA-256 of their canonical N-Quads: " + Convert.ToHexStringLower(SHA256.HashData(canonical));
    }
}
