// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Threading;
using Xunit;

namespace Varve.TestLimits.Fixture.Tests;

// A test that stalls: it sleeps far past any limit the fixture job gives it,
// so the hang dump must fire, name it, and write a dump (#405).
public sealed class Stall
{
    [Fact]
    public void SleepsPastTheLimit() => Thread.Sleep(TimeSpan.FromMinutes(10));
}

// Tests that crawl: each ends well inside the hang dump's timeout, so no dump
// fires, but together they run past the job's limit. The job must stop them
// there and say the run was slow, not stalled, naming the slowest that
// finished. A class's tests run one after another.
public sealed class Slow
{
    [Fact]
    public void Crawl01() => Thread.Sleep(TimeSpan.FromSeconds(6));

    [Fact]
    public void Crawl02() => Thread.Sleep(TimeSpan.FromSeconds(7));

    [Fact]
    public void Crawl03() => Thread.Sleep(TimeSpan.FromSeconds(8));

    [Fact]
    public void Crawl04() => Thread.Sleep(TimeSpan.FromSeconds(6));

    [Fact]
    public void Crawl05() => Thread.Sleep(TimeSpan.FromSeconds(7));

    [Fact]
    public void Crawl06() => Thread.Sleep(TimeSpan.FromSeconds(8));

    [Fact]
    public void Crawl07() => Thread.Sleep(TimeSpan.FromSeconds(6));

    [Fact]
    public void Crawl08() => Thread.Sleep(TimeSpan.FromSeconds(7));

    [Fact]
    public void Crawl09() => Thread.Sleep(TimeSpan.FromSeconds(8));

    [Fact]
    public void Crawl10() => Thread.Sleep(TimeSpan.FromSeconds(6));
}
