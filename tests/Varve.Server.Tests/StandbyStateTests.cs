// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Varve.Management;
using Varve.Protocol.Model;
using Varve.Store.Tests.Objects;
using Xunit;

namespace Varve.Server.Tests;

/// <summary>
/// #404: what a warm standby following another writer is listed as. Two of
/// the server's own <see cref="Fleet"/>s over a store in memory: <c>a</c>
/// writes the system dataset and is the dataset's placed writer, and
/// <c>b</c> is its standby (ADR 0180). Neither runs its interval loop: the
/// test advances <c>b</c> itself, and holds its first open by a signal.
/// </summary>
public sealed class StandbyStateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The standby is listed opening only while its own first open runs, and
    /// open, in the role standby, from then on: never opening while it follows
    /// the writer, warm or not (ADR 0163, amended 2026-12-08).
    /// </summary>
    [Fact]
    public async Task A_warm_standby_following_another_writer_is_listed_open_not_opening()
    {
        MemoryObjectStore store = new();
        string caches = Directory.CreateTempSubdirectory("varve-standby-state-").FullName;

        try
        {
            // Both start before d is declared, so that b's first open of d is in a round the test makes.
            await using Fleet a = await StartAsync("a", store, caches);
            await using Fleet b = await StartAsync("b", store, caches);
            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int once = 0;
            b.Datasets.Opening = async (name, cancellationToken) =>
            {
                if (name == "d" && Interlocked.Exchange(ref once, 1) == 0)
                {
                    reached.TrySetResult();
                    await release.Task.WaitAsync(cancellationToken);
                }
            };

            await RunningServer.DeclareAsync(a,
                "@prefix varve: <" + ManagementVocabulary.Namespace + "> .\n"
                + "<" + ManagementVocabulary.DatasetGraphPrefix + "d> {\n"
                + "  <urn:fleet:d> a varve:Dataset ; varve:datasetName \"d\" ; varve:storage varve:ObjectStorage ;\n"
                + "    varve:placedOn \"a\" ; varve:standbyOn \"b\" ; varve:automaticHandover true .\n"
                + "}\n");
            DatasetName d = new("d");
            Assert.Equal(DatasetState.Open, Listed(a, d).State);
            Assert.Equal(DatasetRole.Writer, Listed(a, d).Role);

            // b's first round opens d as a standby; held at the attempt, it is opening.
            Task first = b.AdvanceAsync(Ct).AsTask();
            // A bound on a hang only: no outcome depends on it.
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assert.Equal(DatasetState.Opening, Listed(b, d).State);

            release.TrySetResult();
            await first;
            Assert.Equal(DatasetState.Open, Listed(b, d).State);
            Assert.Equal(DatasetRole.Standby, Listed(b, d).Role);

            // It follows the writer, tailing each round, and becomes warm: open throughout, never opening.
            for (int round = 0; round < 3; round++)
            {
                await b.AdvanceAsync(Ct);
                Assert.Equal(DatasetState.Open, Listed(b, d).State);
                Assert.Equal(DatasetRole.Standby, Listed(b, d).Role);
            }

            Assert.True(b.Datasets.StandbyOf(d).Warm, "the standby did not become warm in three rounds");
            Assert.Equal(DatasetState.Open, Listed(b, d).State);
        }
        finally
        {
            Directory.Delete(caches, recursive: true);
        }
    }

    private static DatasetEntry Listed(Fleet fleet, DatasetName dataset) => fleet.Datasets.List().Single(entry => entry.Name == dataset);

    private static async Task<Fleet> StartAsync(string instance, MemoryObjectStore store, string caches)
    {
        ServerSettings settings = new();
        settings.Auth.Mode = "Anonymous";
        settings.ObjectStorage.Provider = "Azure";
        settings.ObjectStorage.ContainerUrl = "https://fleet.invalid/standby";
        settings.ObjectStorage.CachePath = Path.Combine(caches, instance);
        settings.ObjectStorage.Instance = instance;
        settings.Fleet.Writer = "a";
        settings.Fleet.FollowInterval = TimeSpan.FromMinutes(1);
        return await Fleet.StartAsync(settings, ObjectStores.Over(store, settings.ObjectStorage, TimeProvider.System), recordBootstrap: false, TimeProvider.System, NullLogger.Instance, new HttpContextAccessor(), Ct);
    }
}
