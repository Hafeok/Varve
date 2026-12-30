// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Varve.Store.Log;
using Xunit;

namespace Varve.Store.Tests;

/// <summary>
/// #476, ADR 0164 as amended 2026-12-30: a follower has no write window. The
/// allowance for a batch torn by power loss (ADR 0124) is for a writer that
/// recovers its own log; in a follower's copy, a break with any later commit
/// after it is damage, and it refuses. A tail that is only cut short is
/// still ignored until the rest of it arrives.
/// </summary>
public sealed class FollowerDamagedLogTests
{
    /// <summary>The issue's reproduction: 201 commits, one byte changed after position 119, copied into a file replica.</summary>
    [Fact]
    public async Task a_file_replica_with_one_byte_changed_mid_log_refuses_to_open()
    {
        Source source = await Source.OfAsync(201);
        byte[] log = source.Log.ToArray();
        log[source.Ends[118] + LogFormat.RecordHeaderLength + 3] ^= 0x01;
        Assert.True(log.Length < LogFormat.WriteWindowBytes);

        await using TemporaryDirectory directory = new(flushes: false);
        Replica replica = await Replica.StartAsync(await directory.OpenAsync(), source.Manifest, log);

        LogVerificationException refused = await Assert.ThrowsAsync<LogVerificationException>(async () =>
            await Dataset.OpenFollowerAsync(replica, T.Options(), T.Ct));
        Assert.Equal(new Position(120), refused.Position);
    }

    /// <summary>I6 for a follower, at every byte: a change before the newest commit refuses, and one in it never opens at the same head.</summary>
    [Fact]
    public async Task a_change_at_any_byte_before_the_newest_commit_refuses()
    {
        Source source = await Source.OfAsync(5);
        int newest = source.Ends[^2];

        for (int at = LogFormat.SegmentHeaderLength; at < source.Log.Length; at++)
        {
            byte[] log = source.Log.ToArray();
            log[at] ^= 0x40;
            Replica replica = await Replica.StartAsync(new MemoryStorage(), source.Manifest, log);

            try
            {
                await using Dataset follower = await Dataset.OpenFollowerAsync(replica, T.Options(), T.Ct);
                Assert.True(at >= newest, "A change at byte " + at + ", before the newest commit, opened at position " + follower.Head + ".");
                Assert.Equal(new Position(4), follower.Head);
            }
            catch (LogVerificationException)
            {
            }
        }
    }

    /// <summary>A copy cut anywhere in the newest commit opens at the commit before it, and reads on when the rest arrives.</summary>
    [Fact]
    public async Task a_torn_newest_commit_is_ignored_until_the_rest_of_it_arrives()
    {
        Source source = await Source.OfAsync(5);

        for (int cut = source.Ends[^2]; cut < source.Log.Length; cut++)
        {
            Replica replica = await Replica.StartAsync(new MemoryStorage(), source.Manifest, source.Log.AsMemory(0, cut));
            await using Dataset follower = await Dataset.OpenFollowerAsync(replica, T.Options(), T.Ct);
            Assert.Equal(new Position(4), follower.Head);

            replica.Arrives(source.Log.AsMemory(cut));
            Assert.Equal(new Position(5), await follower.AdvanceAsync(T.Ct));
        }
    }

    /// <summary>
    /// Damage in the newest commit reads as torn, which nothing can tell it
    /// from, until a later commit arrives behind it. Then the advance
    /// refuses, every time, and so does a takeover, before it claims.
    /// </summary>
    [Fact]
    public async Task damage_that_a_later_commit_arrives_behind_refuses_the_advance_and_the_takeover()
    {
        Source source = await Source.OfAsync(5);
        byte[] log = source.Log.ToArray();
        log[source.Ends[2] + LogFormat.RecordHeaderLength + 3] ^= 0x01;
        Replica replica = await Replica.StartAsync(new MemoryStorage(), source.Manifest, log.AsMemory(0, source.Ends[3]));
        await using Dataset follower = await Dataset.OpenFollowerAsync(replica, T.Options(), T.Ct);
        Assert.Equal(new Position(3), follower.Head);

        replica.Arrives(log.AsMemory(source.Ends[3]));

        await Assert.ThrowsAsync<LogVerificationException>(async () => await follower.AdvanceAsync(T.Ct));
        await Assert.ThrowsAsync<LogVerificationException>(async () => await follower.AdvanceAsync(T.Ct));

        bool claimed = false;
        await Assert.ThrowsAsync<LogVerificationException>(async () => await follower.TakeWriteAsync(
            _ =>
            {
                claimed = true;
                return ValueTask.FromResult(true);
            },
            T.Ct));
        Assert.False(claimed);
        Assert.Equal(new Position(3), follower.Head);
        Assert.True(follower.IsFollower);
    }

    /// <summary>
    /// A writer's log may hold a batch torn by power loss. Once the writer has
    /// recovered, its abandoned trailer names the head, and a follower of the
    /// same bytes opens and reads on past the break.
    /// </summary>
    [Fact]
    public async Task a_torn_batch_its_writer_has_recovered_from_is_followed()
    {
        Source source = await Source.OfAsync(5);
        byte[] log = source.Log.ToArray();
        log[source.Ends[2] + LogFormat.RecordHeaderLength + 3] ^= 0x01;
        MemoryStorage storage = MemoryStorage.FromLog(source.Manifest, [log]);

        await using (Dataset writer = await Dataset.OpenAsync(storage, T.Options(), T.Ct))
        {
            Assert.Equal(new Position(3), writer.Head);
            Assert.Equal(CommitOutcome.Committed, (await writer.CommitAsync(Quad(100), T.Ct)).Outcome);
        }

        await using Dataset follower = await Dataset.OpenFollowerAsync(new Replica(storage), T.Options(), T.Ct);
        Assert.Equal(new Position(4), follower.Head);
    }

    private static CommitRequestBuilder Quad(int i) =>
        new CommitRequestBuilder().Assert(T.Iri("s" + i), T.Iri("p"), T.Literal("o" + i));

    /// <summary>A log of one segment, written one commit at a time, and where each commit's records end.</summary>
    private sealed record Source(ReadOnlyMemory<byte> Manifest, byte[] Log, IReadOnlyList<int> Ends)
    {
        public static async Task<Source> OfAsync(int commits)
        {
            MemoryStorage storage = new();
            List<int> ends = [];

            await using (Dataset dataset = await Dataset.CreateAsync(storage, T.Id, T.Options(), T.Ct))
            {
                for (int i = 0; i < commits; i++)
                {
                    Assert.Equal(CommitOutcome.Committed, (await dataset.CommitAsync(Quad(i), T.Ct)).Outcome);
                    ends.Add((int)Assert.Single(await storage.Log.ListSegmentsAsync(T.Ct)).Length.Value);
                }
            }

            (ReadOnlyMemory<byte> manifest, List<byte[]> segments) = await T.CopyLogAsync(storage);
            return new Source(manifest, Assert.Single(segments), ends);
        }
    }

    /// <summary>A storage another process's log bytes are copied into as they arrive, checked by nothing on the way in.</summary>
    private sealed class Replica(IStorage storage) : ITailingStorage
    {
        private ReadOnlyMemory<byte> _arrived;

        public ISegmentStore Log => storage.Log;

        public IDerivedStore Derived => storage.Derived;

        public static async Task<Replica> StartAsync(IStorage storage, ReadOnlyMemory<byte> manifest, ReadOnlyMemory<byte> log)
        {
            await storage.Log.WriteManifestAsync(manifest, T.Ct);
            await storage.Log.CreateSegmentAsync(T.Ct);
            Replica replica = new(storage);
            replica.Arrives(log);
            await replica.RefreshAsync(T.Ct);
            return replica;
        }

        public void Arrives(ReadOnlyMemory<byte> bytes) => _arrived = bytes;

        public async ValueTask<bool> RefreshAsync(CancellationToken cancellationToken)
        {
            if (_arrived.IsEmpty)
            {
                return false;
            }

            await storage.Log.AppendAsync(new SegmentId(0), _arrived, cancellationToken);
            await storage.Log.FlushAsync(new SegmentId(0), cancellationToken);
            _arrived = default;
            return true;
        }
    }
}
