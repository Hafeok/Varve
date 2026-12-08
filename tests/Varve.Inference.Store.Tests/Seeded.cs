// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using CsCheck;

namespace Varve.Inference.Store.Tests;

/// <summary>
/// A property that runs longer than a minute names its seed before it starts
/// (#405). It chooses one seed, prints it once, and draws every sample's seed
/// from it, so a hang's output (the hang dump stops the run, and the test
/// platform prints what the test wrote) names the seed that reproduces it.
/// CsCheck's own <c>seed:</c> fixes only the first sample and draws the rest
/// at random, so it cannot do this alone. Each sample runs once from its
/// seed. On a failure, CsCheck runs again from that sample's seed for the
/// property's whole count, which is how it shrinks, so a failure is reported
/// as small as before. No sample is discarded, and nothing is timed.
/// <c>VARVE_PROPERTY_SEED</c> replays a printed seed.
/// </summary>
internal static class Seeded
{
    internal static void Sample<T>(Gen<T> gen, Action<T> assert, long iter, string property)
    {
        string seed = Environment.GetEnvironmentVariable("VARVE_PROPERTY_SEED")
            ?? new PCG((uint)Random.Shared.Next(), (ulong)Random.Shared.NextInt64()).ToString();
        Console.Error.WriteLine($"{property}: seed {seed} ({iter} samples); VARVE_PROPERTY_SEED={seed} runs the same samples");

        PCG samples = PCG.Parse(seed);
        for (long i = 0; i < iter; i++)
        {
            string sample = new PCG(samples.Next(), samples.Next64()).ToString();
            try
            {
                gen.Sample(assert, seed: sample, iter: 1, threads: 1);
            }
            catch (CsCheckException)
            {
                Console.Error.WriteLine($"{property}: sample {i + 1} of {iter} failed, from seed {sample}; shrinking from it");
                gen.Sample(assert, seed: sample, iter: iter, threads: 1);
                throw;
            }
        }
    }
}
