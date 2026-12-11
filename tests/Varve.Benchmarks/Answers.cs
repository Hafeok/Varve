// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Varve.Rdf;
using Varve.Sparql.Evaluation;
using Varve.Sparql.Evaluation.Model;
using Varve.Store;

namespace Varve.Benchmarks;

/// <summary>
/// Varve's answer to a workload, as the Oxigraph harness
/// (<c>oxigraph/harness</c>) checks it before it times anything (#381): a
/// count, and where the answer is a set of rows, the SHA-256 of its canonical
/// form.
/// </summary>
/// <remarks>
/// <para>
/// The canonical form, which the harness computes the same way:
/// </para>
/// <list type="bullet">
/// <item><b>solutions</b>: one line per solution, the projected variables'
/// terms in projection order, each in canonical N-Triples term syntax or empty
/// when unbound, separated by a tab; the lines sorted by their UTF-8 bytes, so
/// a multiset and not an order; the SHA-256 of the lines, each ended by a line
/// feed, after a first line of the variables' names separated by tabs.</item>
/// <item><b>triples</b> and <b>quads</b>: canonical N-Triples or N-Quads lines,
/// each ended by a line feed, distinct, sorted by their UTF-8 bytes.</item>
/// <item><b>document</b>: the bytes of a document as written.</item>
/// </list>
/// <para>
/// A blank node in an answer is refused rather than hashed: its label is
/// the engine's own, and no workload here has one.
/// </para>
/// </remarks>
internal static partial class Answers
{
    internal sealed record Answer(string Kind, long Count, string? Sha256, string? Sha256ByValue = null, long? ByValueLiterals = null);

    /// <summary>Writes <c>expected.json</c>: the workload's name and each answer, by name, in the order given.</summary>
    internal static void Write(string path, string workload, string producedBy, IEnumerable<(string Name, Answer Answer)> answers)
    {
        using FileStream file = File.Create(path);
        using Utf8JsonWriter json = new(file, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("workload", workload);
        json.WriteString("producedBy", producedBy);
        json.WriteStartObject("answers");

        foreach ((string name, Answer answer) in answers)
        {
            json.WriteStartObject(name);
            json.WriteString("kind", answer.Kind);
            json.WriteNumber("count", answer.Count);

            if (answer.Sha256 is { } hash)
            {
                json.WriteString("sha256", hash);
            }

            if (answer.Sha256ByValue is { } byValue)
            {
                json.WriteString("sha256ByValue", byValue);
            }

            if (answer.ByValueLiterals is { } literals)
            {
                json.WriteNumber("byValueLiterals", literals);
            }

            json.WriteEndObject();
        }

        json.WriteEndObject();
        json.WriteEndObject();
    }

    /// <summary>The answer of a query: solutions or triples, whichever it returns.</summary>
    internal static Answer Of(QueryResults results) => results switch
    {
        SolutionResults solutions => Solutions(solutions),
        TripleResults triples => Triples(triples),
        _ => throw new InvalidOperationException("A workload query answered " + results.Kind + "."),
    };

    internal static Answer Solutions(SolutionResults solutions)
    {
        List<string> lines = [];
        StringBuilder line = new();

        while (solutions.MoveNext())
        {
            line.Clear();

            for (int column = 0; column < solutions.Variables.Count; column++)
            {
                if (column > 0)
                {
                    line.Append('\t');
                }

                if (solutions.TryGetTerm(new ColumnIndex(column), out RdfTerm? term))
                {
                    line.Append(Term(term));
                }
            }

            lines.Add(line.ToString());
        }

        StringBuilder header = new();

        for (int column = 0; column < solutions.Variables.Count; column++)
        {
            _ = column > 0 ? header.Append('\t') : header;
            header.Append(solutions.Variables[column].Name);
        }

        return new Answer("solutions", lines.Count, Digest(header.ToString(), lines, distinct: false), Digest(header.ToString(), ByValue(lines), distinct: false), NonCanonical(lines, distinct: false));
    }

    internal static Answer Triples(TripleResults triples)
    {
        List<string> lines = [];

        while (triples.MoveNext())
        {
            lines.Add(Term(triples.Subject) + " " + Term(triples.Predicate) + " " + Term(triples.Object) + " .");
        }

        lines.Sort(StringComparer.Ordinal);
        int distinct = Distinct(lines);
        return new Answer("triples", distinct, Digest(null, lines, distinct: true), Digest(null, ByValue(lines), distinct: true), NonCanonical(lines, distinct: true));
    }

    /// <summary>The quads a pinned view matches for a pattern, as a set.</summary>
    internal static Answer Quads(DatasetView view, TermHandle subject, TermHandle predicate, GraphPattern graph)
    {
        List<string> lines = [];
        ArrayBufferWriter<byte> output = new();
        using IQuadCursor cursor = view.Match(subject, predicate, TermHandle.None, graph);

        while (cursor.MoveNext())
        {
            output.ResetWrittenCount();
            Varve.Turtle.NQuadsWriter.Write(output, cursor.Current, view, new Varve.Turtle.WriteOptions { Syntax = Varve.Turtle.RdfSyntax.NQuads });
            string written = Encoding.UTF8.GetString(output.WrittenSpan);
            Refuse(written);
            lines.Add(written[..^1]);
        }

        lines.Sort(StringComparer.Ordinal);
        int distinct = Distinct(lines);
        return new Answer("quads", distinct, Digest(null, lines, distinct: true), Digest(null, ByValue(lines), distinct: true), NonCanonical(lines, distinct: true));
    }

    /// <summary>The quads of several patterns, as one multiset: each pattern's matches in turn.</summary>
    internal static Answer QuadsOfAll(DatasetView view, IEnumerable<(TermHandle Subject, TermHandle Predicate, GraphPattern Graph)> patterns)
    {
        List<string> lines = [];
        ArrayBufferWriter<byte> output = new();

        foreach ((TermHandle subject, TermHandle predicate, GraphPattern graph) in patterns)
        {
            using IQuadCursor cursor = view.Match(subject, predicate, TermHandle.None, graph);

            while (cursor.MoveNext())
            {
                output.ResetWrittenCount();
                Varve.Turtle.NQuadsWriter.Write(output, cursor.Current, view, new Varve.Turtle.WriteOptions { Syntax = Varve.Turtle.RdfSyntax.NQuads });
                string written = Encoding.UTF8.GetString(output.WrittenSpan);
                Refuse(written);
                lines.Add(written[..^1]);
            }
        }

        lines.Sort(StringComparer.Ordinal);
        return new Answer("quads", lines.Count, Digest(null, lines, distinct: false), Digest(null, ByValue(lines), distinct: false), NonCanonical(lines, distinct: false));
    }

    /// <summary>A document's bytes as written: its line count and SHA-256.</summary>
    internal static Answer Document(ReadOnlySpan<byte> document)
    {
        long lines = 0;

        foreach (byte b in document)
        {
            lines += b == (byte)'\n' ? 1 : 0;
        }

        return new Answer("document", lines, Convert.ToHexStringLower(SHA256.HashData(document)));
    }

    /// <summary>
    /// The lines with every <c>xsd:integer</c> and <c>xsd:decimal</c> literal
    /// written in its XSD 1.1 canonical form: the form an engine that stores
    /// typed literals by value answers with (<c>docs/spec/sparql-evaluation.md</c>
    /// §13.4). The harness accepts an answer equal to Varve's by value only on
    /// the <c>StoreDataset</c> workloads (ruling (b) on #381, 2026-12-11) and
    /// marks each such row; for a query it only says why the check failed.
    /// </summary>
    private static List<string> ByValue(List<string> lines) =>
        [.. lines.Select(line => Numeric().Replace(line, match => "\"" + Canonical(match.Groups[1].Value, match.Groups[2].Value == "decimal") + "\"^^<http://www.w3.org/2001/XMLSchema#" + match.Groups[2].Value + ">"))];

    /// <summary>
    /// How many <c>xsd:integer</c> and <c>xsd:decimal</c> literals in the
    /// answer (sorted lines; each distinct line once where the answer is a
    /// set) are not in canonical form: the number an agreement by value rests
    /// on, which the harness names beside each such row (ruling (b) on #381).
    /// </summary>
    private static long NonCanonical(List<string> lines, bool distinct)
    {
        lines.Sort(StringComparer.Ordinal);
        long count = 0;

        for (int i = 0; i < lines.Count; i++)
        {
            if (distinct && i > 0 && string.Equals(lines[i], lines[i - 1], StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in Numeric().Matches(lines[i]))
            {
                count += string.Equals(match.Groups[1].Value, Canonical(match.Groups[1].Value, match.Groups[2].Value == "decimal"), StringComparison.Ordinal) ? 0 : 1;
            }
        }

        return count;
    }

    [GeneratedRegex("\"([-+]?[0-9]*\\.?[0-9]*)\"\\^\\^<http://www\\.w3\\.org/2001/XMLSchema#(integer|decimal)>")]
    private static partial Regex Numeric();

    private static string Canonical(string lexical, bool isDecimal)
    {
        bool negative = lexical.StartsWith('-');
        string unsigned = lexical.TrimStart('+', '-');
        int point = unsigned.IndexOf('.', StringComparison.Ordinal);
        string whole = (point < 0 ? unsigned : unsigned[..point]).TrimStart('0');
        string fraction = point < 0 ? string.Empty : unsigned[(point + 1)..].TrimEnd('0');
        whole = whole.Length == 0 ? "0" : whole;
        bool zero = whole == "0" && fraction.Length == 0;
        string sign = negative && !zero ? "-" : string.Empty;
        return isDecimal && fraction.Length > 0 ? sign + whole + "." + fraction : sign + whole;
    }

    private static string Term(RdfTerm term)
    {
        if (term.Kind == RdfTermKind.BlankNode)
        {
            throw new InvalidOperationException("A workload's answer holds a blank node; its label is the engine's own and is not hashed.");
        }

        return UpdateWorkload.Term(term);
    }

    private static void Refuse(string line)
    {
        if (line.Contains(" _:", StringComparison.Ordinal) || line.StartsWith("_:", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("A workload's answer holds a blank node; its label is the engine's own and is not hashed.");
        }
    }

    private static int Distinct(List<string> sorted)
    {
        int count = 0;

        for (int i = 0; i < sorted.Count; i++)
        {
            count += i == 0 || !string.Equals(sorted[i], sorted[i - 1], StringComparison.Ordinal) ? 1 : 0;
        }

        return count;
    }

    private static string Digest(string? header, List<string> lines, bool distinct)
    {
        lines.Sort(StringComparer.Ordinal);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        if (header is not null)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(header + "\n"));
        }

        for (int i = 0; i < lines.Count; i++)
        {
            if (distinct && i > 0 && string.Equals(lines[i], lines[i - 1], StringComparison.Ordinal))
            {
                continue;
            }

            hash.AppendData(Encoding.UTF8.GetBytes(lines[i] + "\n"));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
