// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Varve.Store;
using Varve.Store.Log;
using Xunit;

namespace Varve.Server.Tests;

/// <summary>
/// The management plane (ADR 0163) through the real host: a dataset declared,
/// listed, administered, declared closed, reopened and deleted; a declared
/// dataset served again after a restart, and one that fails to open listed as
/// failed, in readiness too, and opened once its holder lets go; the settings
/// converged by the writer.
/// </summary>
public class ManagementTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Open = "{\"state\":\"open\"}";
    private const string Closed = "{\"state\":\"closed\"}";

    [Fact]
    public async Task A_dataset_is_declared_listed_administered_closed_and_deleted()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            await using RunningServer server = await Start(root, ("Varve:Datasets:m:Storage", "Memory"));

            // Declared, and it serves at once.
            Assert.Equal(HttpStatusCode.Created, (await Declare(server, "people", "File")).StatusCode);

            // The same declaration again commits nothing; an invalid one is refused, naming its finding.
            Assert.Equal(HttpStatusCode.NoContent, (await Declare(server, "people", "File")).StatusCode);
            HttpResponseMessage invalid = await Trig(server, HttpMethod.Put, "manage/datasets/people", "<urn:people> <https://w3id.org/varve/ns#storage> <https://w3id.org/varve/ns#Tape> .");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
            Assert.Contains("declaration-invalid", await invalid.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.BadRequest, (await Declare(server, "-bad", "File")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Update(server, "people", "INSERT DATA { <http://ex/s> <http://ex/p> \"1\" }")).StatusCode);
            Assert.True(Directory.Exists(Path.Combine(root, "people", "log")));

            // Listed with the other, each declared, written here.
            JsonDocument list = await Json(await Send(server, HttpMethod.Get, "manage/datasets"));
            Dictionary<string, JsonElement> byName = [];

            foreach (JsonElement entry in list.RootElement.GetProperty("datasets").EnumerateArray())
            {
                byName[entry.GetProperty("name").GetString()!] = entry;
            }

            Assert.Equal(["m", "people"], byName.Keys);
            Assert.Equal("open", byName["people"].GetProperty("state").GetString());
            Assert.Equal("File", byName["people"].GetProperty("storage").GetString());
            Assert.Equal("declared", byName["people"].GetProperty("origin").GetString());
            Assert.Equal("writer", byName["people"].GetProperty("role").GetString());
            Assert.Equal(1, byName["people"].GetProperty("head").GetInt64());

            // The declaration reads back as TriG, its graph's version the ETag.
            HttpResponseMessage declared = await Send(server, HttpMethod.Get, "manage/datasets/people");
            Assert.Equal("application/trig", declared.Content.Headers.ContentType?.MediaType);
            Assert.Contains("\"people\"", await declared.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            string version = declared.Headers.ETag!.Tag;

            // Status carries the projection.
            JsonDocument status = await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/status"));
            Assert.Equal("open", status.RootElement.GetProperty("state").GetString());
            Assert.Equal(1, status.RootElement.GetProperty("projection").GetProperty("position").GetInt64());
            Assert.Equal(0, status.RootElement.GetProperty("projection").GetProperty("lag").GetInt64());

            // A checkpoint at the head, then one at a position the dataset has not reached.
            HttpResponseMessage checkpoint = await Send(server, HttpMethod.Post, "manage/datasets/people/checkpoints");
            Assert.Equal(HttpStatusCode.Created, checkpoint.StatusCode);
            Assert.Equal("1", checkpoint.Headers.GetValues("Varve-Position").Single());
            Assert.Equal(HttpStatusCode.NotFound, (await Send(server, HttpMethod.Post, "manage/datasets/people/checkpoints?at=9")).StatusCode);

            // The settings: declared, read with the graph's version, refused
            // under a stale If-Match, and converged by the writer: a Settings
            // commit at the dataset's position 2 (ADR 0163 point 10).
            HttpResponseMessage settings = await Send(server, HttpMethod.Get, "manage/datasets/people/settings");
            Assert.Equal(version, settings.Headers.ETag?.Tag);
            Assert.Equal("AllHistory", (await Json(settings)).RootElement.GetProperty("defaultAccessScope").GetString());
            const string Current = "<urn:varve:from-config:people> <https://w3id.org/varve/ns#defaultAccessScope> <https://w3id.org/varve/ns#Current> .";
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await Trig(server, HttpMethod.Put, "manage/datasets/people/settings", Current, ifMatch: "\"0\"")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Trig(server, HttpMethod.Put, "manage/datasets/people/settings", Current, ifMatch: version)).StatusCode);
            Assert.Equal("Current", (await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/settings"))).RootElement.GetProperty("defaultAccessScope").GetString());
            status = await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/status"));
            Assert.Equal("Current", status.RootElement.GetProperty("settings").GetProperty("defaultAccessScope").GetString());
            Assert.Equal(2, status.RootElement.GetProperty("head").GetInt64());

            // Delete refuses a dataset declared open; declared closed, it closes everywhere.
            Assert.Equal(HttpStatusCode.Conflict, (await Send(server, HttpMethod.Delete, "manage/datasets/people")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Put, "manage/datasets/people/state", Closed)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(server, HttpMethod.Get, "manage/datasets/people/status")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Put, "manage/datasets/people/state", Closed)).StatusCode);
            Assert.Equal("closed", (await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/state"))).RootElement.GetProperty("state").GetString());

            // Declared open again, it serves what it held.
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Put, "manage/datasets/people/state", Open)).StatusCode);
            Assert.Equal("open", (await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/state"))).RootElement.GetProperty("state").GetString());
            status = await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/status"));
            Assert.Equal(2, status.RootElement.GetProperty("head").GetInt64());

            // Closed, then deleted: the declaration is gone, and the writer deleted the directory.
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Put, "manage/datasets/people/state", Closed)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Delete, "manage/datasets/people")).StatusCode);
            Assert.False(Directory.Exists(Path.Combine(root, "people")));
            Assert.Equal(HttpStatusCode.NotFound, (await Send(server, HttpMethod.Delete, "manage/datasets/people")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(server, HttpMethod.Put, "manage/datasets/people/state", Open)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(server, HttpMethod.Get, "manage/datasets/people/state")).StatusCode);

            // Every declaration is a commit of the system dataset, at a position the management plane names.
            HttpResponseMessage systemRead = await Send(server, HttpMethod.Get, "manage/system");
            string requestId = systemRead.Headers.GetValues("Varve-Request-Id").Single();
            JsonDocument system = await Json(systemRead);
            Assert.Equal("writer", system.RootElement.GetProperty("role").GetString());

            // It names the instance that answered, as its request ids do (#193).
            string instance = system.RootElement.GetProperty("instance").GetString()!;
            Assert.NotEmpty(instance);
            Assert.StartsWith(instance + ":", requestId, StringComparison.Ordinal);
            Assert.True(system.RootElement.GetProperty("position").GetInt64() >= 6);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // #189, ADR 0163 point 6: the state route reads and writes the dataset's
    // declaration graph, so its GET sends that graph's version as the ETag,
    // the same as /manage/datasets/{name}, and a declaring PUT is made under
    // If-Match against it.
    [Fact]
    public async Task The_state_route_sends_the_declarations_version_and_a_put_honours_if_match()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            await using RunningServer server = await Start(root);
            Assert.Equal(HttpStatusCode.Created, (await Declare(server, "people", "File")).StatusCode);

            string tag = (await Send(server, HttpMethod.Get, "manage/datasets/people")).Headers.ETag!.Tag;
            Assert.Equal(tag, (await Send(server, HttpMethod.Get, "manage/datasets/people/state")).Headers.ETag!.Tag);

            // A stale tag is refused, naming the graph that moved, and nothing is committed.
            long version = long.Parse(tag.Trim('"'), System.Globalization.CultureInfo.InvariantCulture);
            HttpResponseMessage stale = await State(server, Closed, "\"" + (version - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"");
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
            string problem = await stale.Content.ReadAsStringAsync(Ct);
            Assert.Contains("precondition-failed", problem, StringComparison.Ordinal);
            Assert.Contains("https://w3id.org/varve/ns#manage/dataset/people", problem, StringComparison.Ordinal);
            Assert.Equal("open", (await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/state"))).RootElement.GetProperty("state").GetString());
            Assert.Equal(tag, (await Send(server, HttpMethod.Get, "manage/datasets/people")).Headers.ETag!.Tag);

            // A malformed tag, or more than one, is a bad request.
            Assert.Equal(HttpStatusCode.BadRequest, (await State(server, Closed, "people")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await State(server, Closed, tag + ", \"1\"")).StatusCode);

            // The tag as read applies, and the version moves with it.
            Assert.Equal(HttpStatusCode.NoContent, (await State(server, Closed, tag)).StatusCode);
            string closed = (await Send(server, HttpMethod.Get, "manage/datasets/people/state")).Headers.ETag!.Tag;
            Assert.NotEqual(tag, closed);

            // Any version, or none named, applies as before.
            Assert.Equal(HttpStatusCode.NoContent, (await State(server, Open, "*")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await State(server, Closed, null)).StatusCode);
            Assert.Equal("closed", (await Json(await Send(server, HttpMethod.Get, "manage/datasets/people/state"))).RootElement.GetProperty("state").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_failure_to_open_is_classified_by_whether_a_retry_can_help()
    {
        // ADR 0242: a log that does not verify is damage, wrapped or not; a
        // format this build does not read is configuration; the rest is retried.
        Assert.Equal(Varve.Protocol.Model.DatasetFailure.Damaged, OpenDatasets.Classify(new LogVerificationException("The chain breaks at position 41.")));
        Assert.Equal(Varve.Protocol.Model.DatasetFailure.Damaged, OpenDatasets.Classify(new InvalidOperationException("opening", new LogVerificationException("The chain breaks."))));
        Assert.Equal(Varve.Protocol.Model.DatasetFailure.Configuration, OpenDatasets.Classify(new UnsupportedFormatException("A later format.")));
        Assert.Equal(Varve.Protocol.Model.DatasetFailure.Transient, OpenDatasets.Classify(new IOException("The lease is held elsewhere.")));
    }

    [Fact]
    public async Task A_declared_dataset_is_served_after_a_restart_and_one_that_fails_to_open_is_listed_failed()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            await using (RunningServer first = await Start(root))
            {
                Assert.Equal(HttpStatusCode.Created, (await Declare(first, "kept", "File")).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await Update(first, "kept", "INSERT DATA { <http://ex/s> <http://ex/p> \"1\" }")).StatusCode);
            }

            // A directory held open by another process's lease: ours.
            string held = Path.Combine(root, "held");
            FileStorage holder = await FileStorage.OpenAsync(new DatasetDirectory(held), new FileStorageOptions { Clock = TimeProvider.System }, Ct);
            Dataset holding = await Dataset.CreateAsync(holder, new DatasetId(Guid.NewGuid()), new DatasetOptions { Clock = TimeProvider.System }, Ct);

            try
            {
                // The lease is waited for one second (ADR 0116), then the dataset is listed failed with its holder.
                await using RunningServer second = await Start(root, ("Varve:Lease:WaitFor", "00:00:01"));
                Assert.Equal(HttpStatusCode.Created, (await Declare(second, "held", "File")).StatusCode);
                JsonDocument list = await Json(await Send(second, HttpMethod.Get, "manage/datasets"));
                Dictionary<string, JsonElement> byName = [];

                foreach (JsonElement entry in list.RootElement.GetProperty("datasets").EnumerateArray())
                {
                    byName[entry.GetProperty("name").GetString()!] = entry;
                }

                Assert.Equal("open", byName["kept"].GetProperty("state").GetString());
                Assert.Equal(1, byName["kept"].GetProperty("head").GetInt64());
                Assert.Equal("failed", byName["held"].GetProperty("state").GetString());
                Assert.Contains("held", byName["held"].GetProperty("reason").GetString(), StringComparison.Ordinal);

                // A held lease is tried again: transient (ADR 0242); an open dataset has no failure.
                Assert.Equal("transient", byName["held"].GetProperty("failure").GetString());
                Assert.False(byName["kept"].TryGetProperty("failure", out _));

                // Readiness is a not-ready problem listing the dataset that fails and why (ADR 0113).
                HttpResponseMessage ready = await Send(second, HttpMethod.Get, "health/ready");
                Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
                JsonDocument readiness = await Json(ready);
                Assert.Equal("https://w3id.org/varve/problems/not-ready", readiness.RootElement.GetProperty("type").GetString());
                JsonElement failing = Assert.Single(readiness.RootElement.GetProperty("datasets").EnumerateArray());
                Assert.Equal("held", failing.GetProperty("name").GetString());
                Assert.Equal("failed", failing.GetProperty("state").GetString());

                // Released by its holder, it opens on the fleet's next round.
                await holding.DisposeAsync();
                await holder.DisposeAsync();
                HttpStatusCode state = HttpStatusCode.ServiceUnavailable;

                for (int attempt = 0; attempt < 100 && state != HttpStatusCode.OK; attempt++)
                {
                    await Task.Delay(100, Ct);
                    state = (await Send(second, HttpMethod.Get, "health/ready")).StatusCode;
                }

                Assert.Equal(HttpStatusCode.OK, state);
            }
            finally
            {
                await holding.DisposeAsync();
                await holder.DisposeAsync();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_server_with_only_a_root_starts_with_no_dataset_and_a_memory_dataset_is_declared_and_deleted()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            await using RunningServer server = await Start(root);
            JsonDocument list = await Json(await Send(server, HttpMethod.Get, "manage/datasets"));
            Assert.Empty(list.RootElement.GetProperty("datasets").EnumerateArray());
            Assert.Equal(HttpStatusCode.Created, (await Declare(server, "scratch", "Memory")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Update(server, "scratch", "INSERT DATA { <http://ex/s> <http://ex/p> \"1\" }")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Put, "manage/datasets/scratch/state", Closed)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Send(server, HttpMethod.Delete, "manage/datasets/scratch")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Update(server, "scratch", "INSERT DATA { <http://ex/s> <http://ex/p> \"2\" }")).StatusCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// <c>Varve:Manage:Urls</c> (ADR 0163 point 1): the management plane on a
    /// listener of its own, and on it alone; the data plane not on it.
    /// </summary>
    [Fact]
    public async Task A_management_listener_serves_the_management_plane_alone()
    {
        int port;

        using (System.Net.Sockets.TcpListener probe = new(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        await using RunningServer server = await RunningServer.StartAsync(new Dictionary<string, string>
        {
            ["Varve:Auth:Mode"] = "Anonymous",
            ["Varve:Datasets:d:Storage"] = "Memory",
            ["Varve:Manage:Urls"] = "http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        using HttpClient manage = new() { BaseAddress = new Uri("http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/") };

        Assert.Equal(HttpStatusCode.OK, (await manage.GetAsync(new Uri("manage/system", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await server.Client.GetAsync(new Uri("manage/system", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manage.GetAsync(new Uri("datasets/d/sparql?query=ASK%7B%7D", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await server.Client.GetAsync(new Uri("datasets/d/sparql?query=ASK%7B%7D", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manage.GetAsync(new Uri("health/live", UriKind.Relative), Ct)).StatusCode);
    }

    /// <summary>A dataset's declaration, as TriG in its graph.</summary>
    internal static string Declaration(string name, string storage) =>
        "<urn:varve:from-config:" + name + "> a <https://w3id.org/varve/ns#Dataset> ; <https://w3id.org/varve/ns#datasetName> \"" + name + "\" ; <https://w3id.org/varve/ns#storage> <https://w3id.org/varve/ns#" + storage + "> .";

    private static Task<HttpResponseMessage> Declare(RunningServer server, string name, string storage) =>
        Trig(server, HttpMethod.Put, "manage/datasets/" + name, Declaration(name, storage));

    private static async Task<HttpResponseMessage> Trig(RunningServer server, HttpMethod method, string path, string trig, string? ifMatch = null)
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative)) { Content = new StringContent(trig, Encoding.UTF8, "application/trig") };

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await server.Client.SendAsync(request, Ct);
    }

    /// <summary>
    /// #404: a dataset that failed to open stays failed while its open is
    /// tried again. Every round of the fleet tries a failed dataset again; here
    /// one round is run with the attempt held by a signal, and the list and
    /// readiness are read while it is held. Before the fix the retry released
    /// the entry first, so it was listed closed with no reason and readiness
    /// answered 200 ready, although the dataset could not open.
    /// </summary>
    [Fact]
    public async Task A_dataset_that_failed_to_open_stays_failed_while_its_open_is_tried_again()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            // A directory held open by another process's lease: ours.
            string held = Path.Combine(root, "held");
            FileStorage holder = await FileStorage.OpenAsync(new DatasetDirectory(held), new FileStorageOptions { Clock = TimeProvider.System }, Ct);
            Dataset holding = await Dataset.CreateAsync(holder, new DatasetId(Guid.NewGuid()), new DatasetOptions { Clock = TimeProvider.System }, Ct);

            try
            {
                // The interval loop is left idle: the round below is the only retry.
                await using RunningServer server = await Start(root, ("Varve:Lease:WaitFor", "00:00:01"), ("Varve:Fleet:FollowInterval", "00:01:00"));
                Assert.Equal(HttpStatusCode.Created, (await Declare(server, "held", "File")).StatusCode);
                Assert.Equal("failed", (await EntryAsync(server, "held")).GetProperty("state").GetString());

                // One round, its retry of the open held at the attempt.
                TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
                TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                int once = 0;
                Fleet fleet = server.Started!.Fleet;
                fleet.Datasets.Opening = async (name, cancellationToken) =>
                {
                    if (name == "held" && Interlocked.Exchange(ref once, 1) == 0)
                    {
                        reached.TrySetResult();
                        await release.Task.WaitAsync(cancellationToken);
                    }
                };
                Task round = fleet.AdvanceAsync(Ct).AsTask();
                await reached.Task.WaitAsync(Ct);

                // While the open is tried again: failed, with why, and the instance not ready.
                JsonElement listed = await EntryAsync(server, "held");
                Assert.Equal("failed", listed.GetProperty("state").GetString());
                Assert.Contains("held", listed.GetProperty("reason").GetString(), StringComparison.Ordinal);
                HttpResponseMessage ready = await Send(server, HttpMethod.Get, "health/ready");
                Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
                JsonElement failing = Assert.Single((await Json(ready)).RootElement.GetProperty("datasets").EnumerateArray());
                Assert.Equal("failed", failing.GetProperty("state").GetString());

                release.TrySetResult();
                await round;
                Assert.Equal("failed", (await EntryAsync(server, "held")).GetProperty("state").GetString());
            }
            finally
            {
                await holding.DisposeAsync();
                await holder.DisposeAsync();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// #404, the first-open window: a dataset being opened, whose open waits
    /// for a lease another process holds, is listed opening with why, and
    /// readiness lists it opening and is not ready (ADR 0113 point 2; ADR
    /// 0163, amended 2026-12-08). The first attempt is held by a signal while
    /// the list and readiness are read. Once it fails, the dataset is failed:
    /// what a dataset waiting on a held lease is listed as after its first
    /// attempt. Before, it was listed closed and readiness answered 200 ready.
    /// </summary>
    [Fact]
    public async Task A_dataset_being_opened_is_listed_opening_and_is_not_ready_until_its_first_attempt_ends()
    {
        string root = Directory.CreateTempSubdirectory("varve-manage-").FullName;

        try
        {
            string held = Path.Combine(root, "held");
            FileStorage holder = await FileStorage.OpenAsync(new DatasetDirectory(held), new FileStorageOptions { Clock = TimeProvider.System }, Ct);
            Dataset holding = await Dataset.CreateAsync(holder, new DatasetId(Guid.NewGuid()), new DatasetOptions { Clock = TimeProvider.System }, Ct);

            try
            {
                await using RunningServer server = await Start(root, ("Varve:Lease:WaitFor", "00:00:01"), ("Varve:Fleet:FollowInterval", "00:01:00"));
                TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
                TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                int once = 0;
                server.Started!.Fleet.Datasets.Opening = async (name, cancellationToken) =>
                {
                    if (name == "held" && Interlocked.Exchange(ref once, 1) == 0)
                    {
                        reached.TrySetResult();
                        await release.Task.WaitAsync(cancellationToken);
                    }
                };

                // The declaration's own advance makes the first attempt; it is held there.
                Task<HttpResponseMessage> declaring = Declare(server, "held", "File");
                await reached.Task.WaitAsync(Ct);

                JsonElement listed = await EntryAsync(server, "held");
                Assert.Equal("opening", listed.GetProperty("state").GetString());
                Assert.Contains("lease", listed.GetProperty("reason").GetString(), StringComparison.Ordinal);
                HttpResponseMessage ready = await Send(server, HttpMethod.Get, "health/ready");
                Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
                JsonElement opening = Assert.Single((await Json(ready)).RootElement.GetProperty("datasets").EnumerateArray());
                Assert.Equal("held", opening.GetProperty("name").GetString());
                Assert.Equal("opening", opening.GetProperty("state").GetString());
                Assert.False(string.IsNullOrEmpty(opening.GetProperty("reason").GetString()));

                // The attempt goes on, waits its second for the lease, and fails: failed, with why.
                release.TrySetResult();
                Assert.Equal(HttpStatusCode.Created, (await declaring).StatusCode);
                listed = await EntryAsync(server, "held");
                Assert.Equal("failed", listed.GetProperty("state").GetString());
                Assert.Contains("held", listed.GetProperty("reason").GetString(), StringComparison.Ordinal);
            }
            finally
            {
                await holding.DisposeAsync();
                await holder.DisposeAsync();
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // A dataset's entry in GET /manage/datasets.
    private static async Task<JsonElement> EntryAsync(RunningServer server, string dataset) =>
        (await Json(await Send(server, HttpMethod.Get, "manage/datasets"))).RootElement.GetProperty("datasets").EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == dataset);

    private static Task<RunningServer> Start(string root, params (string Key, string Value)[] more)
    {
        Dictionary<string, string> settings = new()
        {
            ["Varve:Auth:Mode"] = "Anonymous",
            ["Varve:DatasetsRoot"] = root,
        };

        foreach ((string key, string value) in more)
        {
            settings[key] = value;
        }

        return RunningServer.StartAsync(settings);
    }

    private static async Task<HttpResponseMessage> State(RunningServer server, string json, string? ifMatch)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, new Uri("manage/datasets/people/state", UriKind.Relative)) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await server.Client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> Send(RunningServer server, HttpMethod method, string path, string? json = null)
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await server.Client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> Update(RunningServer server, string dataset, string update)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri("datasets/" + dataset + "/sparql", UriKind.Relative))
        {
            Content = new StringContent(update, Encoding.UTF8, "application/sparql-update"),
        };
        return await server.Client.SendAsync(request, Ct);
    }

    private static async Task<JsonDocument> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.ServiceUnavailable, response.StatusCode + ": " + body);
        return JsonDocument.Parse(body);
    }
}
