// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

namespace Varve.Benchmarks;

/// <summary>
/// The benchmark host.
/// </summary>
/// <remarks>
/// Built in CI, never run there, and not a gate. ADR 0027: a benchmark that
/// gates turns a noisy measurement into a flaky build, and a shared runner is
/// the noisiest machine there is. Numbers are taken deliberately, on a stated
/// machine, and reported with the machine.
/// </remarks>
internal static class Program
{
    internal static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--datasets")
        {
            PrintDatasets();
            return;
        }

        if (args.Length == 1 && args[0] == "--sparql-corpus")
        {
            SparqlCorpus.Load().Print();
            return;
        }

        if (args.Length == 1 && args[0] == "--store-sizes")
        {
            StoreSizes.PrintAsync().GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 1 && args[0] == "--file-sizes")
        {
            FileSizes.PrintAsync().GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 3 && args[0] == "--objects")
        {
            ObjectStorageBench.RunAsync(args[1], args[2]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--format3-open")
        {
            ObjectStorageBench.Format3OpenAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length is >= 2 and <= 4 && args[0] == "--extent-maintenance")
        {
            ObjectStorageBench.ExtentMaintenanceAsync(args[1], args.Length > 2 ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 4, args.Length > 3 ? long.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) << 20 : null).GetAwaiter().GetResult();
            return;
        }

        if (args.Length is 3 or 4 && args[0] == "--asof-seek")
        {
            ObjectStorageBench.AsOfSeekAsync(args[1], args[2], args.Length > 3 ? long.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) << 20 : null).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--extent-reads")
        {
            ObjectStorageBench.ExtentReadsAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 1 && args[0] == "--asof-latency")
        {
            AsOfLatency.RunAsync().GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--concurrent-commits")
        {
            ConcurrentCommitBench.RunAsync(int.Parse(args[1], CultureInfo.InvariantCulture)).GetAwaiter().GetResult();
            return;
        }

        // The figures of #412: how long readiness, explain and a stop take beside a binding's pass, the worst of each reported.
        if (args.Length == 4 && args[0] == "--pass-waits")
        {
            Environment.ExitCode = PassWaitBench.RunAsync(args[1], args[2], args[3] == "cross").GetAwaiter().GetResult();
            return;
        }

        // What a kept clash and its premise entries hold, and what the budget charges for them.
        if (args.Length == 2 && args[0] == "--clash-costs")
        {
            InferenceBench.RunClashCosts(int.Parse(args[1], CultureInfo.InvariantCulture));
            return;
        }

        if (args.Length == 4 && args[0] == "--closure-budget")
        {
            InferenceBench.RunClosureBudget(args[1], args[2], args[3] == "cross");
            return;
        }

        // --inference-premise-sets <size> <profile> [held] [links=<per mille>] [axioms=<name>] [graphs=<most>] [nosets]
        if (args.Length is >= 3 and <= 8 && args[0] == "--inference-premise-sets")
        {
            int links = 0;
            int most = int.MaxValue;
            bool sets = true;
            int held = 0;
            string? axioms = null;
            foreach (string extra in args[3..])
            {
                if (extra.StartsWith("links=", StringComparison.Ordinal))
                {
                    links = int.Parse(extra["links=".Length..], CultureInfo.InvariantCulture);
                }
                else if (extra.StartsWith("axioms=", StringComparison.Ordinal))
                {
                    axioms = extra["axioms=".Length..];
                }
                else if (extra == "nosets")
                {
                    sets = false;
                }
                else if (extra.StartsWith("graphs=", StringComparison.Ordinal))
                {
                    most = int.Parse(extra["graphs=".Length..], CultureInfo.InvariantCulture);
                }
                else
                {
                    held = int.Parse(extra, CultureInfo.InvariantCulture);
                }
            }

            if (held > 0)
            {
                InferenceBench.RunPremiseSetCommits(args[1], args[2], held, links);
            }
            else
            {
                InferenceBench.RunPremiseSets(args[1], args[2], links, axioms, most, sets);
            }

            return;
        }

        // --inference-closure <size> <profile> [held commits] [budget minutes a candidate]
        if (args.Length is >= 3 and <= 5 && args[0] == "--inference-closure")
        {
            InferenceBench.Run(args[1], args[2], args.Length >= 4 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 0, args.Length == 5 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 20);
            return;
        }

        if (args.Length == 1 && args[0] == "--graph-index")
        {
            GraphIndexBench.RunAsync().GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--shapes-gate-affected")
        {
            RecShapes.AffectedAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--row-scope-breakdown")
        {
            RowScopeBreakdown.RunAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--validation-projection")
        {
            ValidationProjectionBench.RunAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--idempotency-index")
        {
            IdempotencyIndexBench.RunAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--classification-projection")
        {
            ClassificationProjectionBench.RunAsync(args[1]).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--commit-index")
        {
            CommitIndexBench.RunAsync(int.Parse(args[1], CultureInfo.InvariantCulture)).GetAwaiter().GetResult();
            return;
        }

        if (args.Length is >= 2 and <= 4 && args[0] == "--import-memory")
        {
            Environment.ExitCode = ImportMemory.RunAsync(args[1], args.Length >= 3 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3000, args.Length == 4 ? args[3] : null).GetAwaiter().GetResult();
            return;
        }

        // --server-reserve <Varve.Server binary> [quads] [seconds]
        if (args.Length is >= 2 and <= 4 && args[0] == "--server-reserve")
        {
            Environment.ExitCode = ServerReserve.RunAsync(args[1], args.Length >= 3 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 1_000_000, args.Length == 4 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 120).GetAwaiter().GetResult();
            return;
        }

        if (args.Length >= 2 && args[0] == "--bulk-gate")
        {
            BulkGate.RunAsync(args).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--soak-judge")
        {
            Environment.ExitCode = SoakJudge.Run(args[1], Console.Out);
            return;
        }

        if (args.Length == 2 && args[0] == "--soak-judge-fixtures")
        {
            Environment.ExitCode = SoakJudge.RunFixtures(args[1], Console.Out);
            return;
        }

        if (args.Length >= 2 && args[0] == "--soak")
        {
            Soak.RunAsync(TimeSpan.FromMinutes(double.Parse(args[1], CultureInfo.InvariantCulture)), SoakOptions.Parse(args.AsSpan(2))).GetAwaiter().GetResult();
            return;
        }

        if (args.Length is 2 or 3 && args[0] == "--http")
        {
            HttpLoad.RunAsync(args[1], args.Length == 3 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 10).GetAwaiter().GetResult();
            return;
        }

        if (args.Length == 2 && args[0] == "--bsbm-export")
        {
            Bsbm.Export(args[1]);
            return;
        }

        if (args.Length == 2 && args[0] == "--update-export")
        {
            UpdateWorkload.Export(args[1]);
            return;
        }

        if (args.Length == 2 && args[0] == "--export-cases")
        {
            Differential.Export(args[1]);
            return;
        }

        if (args.Length == 2 && args[0] == "--differential")
        {
            Differential.Compare(args[1]);
            return;
        }

        if (args.Length is 1 or 2 && args[0] == "--suite-time")
        {
            SuiteTime.Run(args.Length == 2 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 5);
            return;
        }

        // The generated project's build is the whole solution's below it: on a
        // four-core container it takes longer than BenchmarkDotNet's default
        // two minutes, which ends the run with no results.
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, ManualConfig.Create(DefaultConfig.Instance).WithBuildTimeout(TimeSpan.FromMinutes(20)));
    }

    /// <summary>
    /// Prints what each dataset is, so <c>README.md</c> states measured numbers
    /// rather than remembered ones. A document's byte count is what separates a
    /// quads-per-second figure for Turtle from one for N-Quads: Turtle says the
    /// same thing in far fewer bytes, so the two are not comparable per quad.
    /// </summary>
    private static void PrintDatasets()
    {
        Report("N-Quads", Dataset.Utf8.Length, Dataset.Quads);
        Report("Turtle", TurtleDataset.Utf8.Length, TurtleDataset.Quads);

        static void Report(string name, int bytes, int quads) =>
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{name}: {bytes:N0} bytes, {quads:N0} quads, {(double)bytes / quads:N1} bytes/quad"));
    }
}
