// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Globalization;
using Varve.Rdf;
using Varve.Sparql.Algebra;
using Varve.Sparql.Evaluation.Compile;
using Varve.Sparql.Evaluation.Optimisation;
using Xunit;
using static Varve.Sparql.Evaluation.Tests.Support;

namespace Varve.Sparql.Evaluation.Tests;

/// <summary>
/// <c>sparql-evaluation.md</c> §8.3's estimate of a closure (#450): a closure
/// with a term at one end is estimated by its first step from that end, so a
/// join puts it before a pattern that matches every node of a kind.
/// </summary>
public class JoinOrderTests
{
    private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>#450's tree, smaller: sites with levels, levels with rooms.</summary>
    private static InMemoryDataset Tree(int sites, int levels, int rooms)
    {
        InMemoryDatasetBuilder builder = new();
        RdfTerm hasPart = Named("hasPart");
        RdfTerm type = RdfTerm.Iri(System.Text.Encoding.UTF8.GetBytes(Rdf + "type"));
        int room = 0;
        for (int s = 0; s < sites; s++)
        {
            RdfTerm site = Named("site-" + s.ToString(CultureInfo.InvariantCulture));
            for (int l = 0; l < levels; l++)
            {
                RdfTerm level = Named("level-" + s.ToString(CultureInfo.InvariantCulture) + "-" + l.ToString(CultureInfo.InvariantCulture));
                builder.Add(site, hasPart, level, null);
                builder.Add(level, type, Named("Level"), null);
                for (int r = 0; r < rooms; r++, room++)
                {
                    RdfTerm part = Named("room-" + room.ToString(CultureInfo.InvariantCulture));
                    builder.Add(level, hasPart, part, null);
                    builder.Add(part, type, Named("Room"), null);
                }
            }
        }

        return builder.ToDataset();
    }

    [Theory]
    [InlineData("SELECT * WHERE { :site-7 :hasPart+ ?x . ?x a :Room }")]
    [InlineData("SELECT * WHERE { :site-7 :hasPart* ?x . ?x a :Room }")]
    [InlineData("SELECT * WHERE { ?x a :Room . :site-7 :hasPart+ ?x }")]
    [InlineData("SELECT * WHERE { ?x a :Room . ?x ^:hasPart+ :site-7 }")]
    [InlineData("SELECT * WHERE { ?x a :Room . :site-7 (:hasPart|:contains)+ ?x }")]
    public void A_closure_from_a_term_goes_before_a_wide_pattern(string text)
    {
        InMemoryDataset tree = Tree(sites: 20, levels: 5, rooms: 15);
        Query query = new PathNormaliser().Rewrite(Parse(text));
        Optimiser optimiser = new(tree, Options());
        Query optimised = optimiser.Optimise(query);

        FirstJoin first = new();
        first.Rewrite(optimised);
        Assert.IsType<PathPattern>(first.Left);
    }

    [Fact]
    public void A_closure_free_at_both_ends_stays_unknown_and_goes_after()
    {
        InMemoryDataset tree = Tree(sites: 20, levels: 5, rooms: 15);
        Query query = new PathNormaliser().Rewrite(Parse("SELECT * WHERE { ?s :hasPart+ ?x . ?x a :Room }"));
        Query optimised = new Optimiser(tree, Options()).Optimise(query);

        FirstJoin first = new();
        first.Rewrite(optimised);
        Assert.IsType<Bgp>(first.Left);
    }

    [Fact]
    public void The_answer_is_the_one_without_the_optimiser()
    {
        InMemoryDataset tree = Tree(sites: 20, levels: 5, rooms: 15);
        const string Text = "SELECT ?x WHERE { :site-7 :hasPart+ ?x . ?x a :Room }";
        List<string> optimised = Run(Text, tree);
        List<string> plain = Run(Text, tree, Options(optimise: false));
        Assert.Equal(75, optimised.Count);
        Assert.Equal(plain, optimised);
    }

    /// <summary>The left operand of the first join in the tree, in pre-order.</summary>
    private sealed class FirstJoin : AlgebraRewriter
    {
        internal QueryPattern? Left { get; private set; }

        protected override QueryPattern RewriteJoin(Join pattern)
        {
            Left ??= pattern.Left;
            return base.RewriteJoin(pattern);
        }
    }
}
