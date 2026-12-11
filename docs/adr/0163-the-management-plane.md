# 0163 — The management plane: a fleet system dataset, declarations as code, `varve apply`

## Status

**Accepted — filed unaccepted by milestone Management plane of #105,
2026-10-19** (ADR 0066). Acceptance is the maintainer's act on the pull
request. Decided by the maintainer:
- on 2026-10-13: separate data and management planes; principal mapping as
  code; TriG as the declaration format; one system dataset per fleet from the
  start;
- on 2026-10-19: write routing by forwarding (point 11, in ADR 0168), and the
  approved plan of #105 with its rulings:
  - the milestone in two releases, the event-schema move in the second (ADR
    0167);
  - `checkpoints` and `status` move to `/manage/`;
  - placement in this milestone, changed by events;
  - `Varve:Datasets` and `Varve:Auth:Datasets` removed;
  - a bootstrap change as an explicit system commit.

**Supersedes:**
- in ADR [0037](0037-server-authentication.md): `ClaimBasedDatasetPermissions`;
- in ADR [0093](0093-datasets-are-the-routing-unit.md): `DatasetsCreatedByConfiguration`
  and `DatasetRoutesAfterAlignment`;
- in ADR [0101](0101-the-server-configuration-aot-shutdown-readiness.md):
  `PermissionsAreCumulative` and `StatusIsTheAdminEndpoint`;
- in ADR [0106](0106-the-admin-api.md): `AdminEndpoints`, `ServerAdminGrant`
  and `DatasetsDiscoveredUnderRoot`;
- in ADR [0107](0107-graph-level-authorisation.md): `GrantsAreScopedByGraphSet`;
- in ADR [0113](0113-health-and-readiness.md): `ReadinessIsEveryDatasetOpenAndWithinLag`;
- in ADR [0117](0117-varve-aspire.md): `WithDatasetDeclaresTheDataset`;
- in ADR [0118](0118-api-alignment-while-everything-is-preview.md):
  `StateIsAResource`, `SettingsAreAResource` and `PutDatasetIsIdempotent`;
- in ADR [0130](0130-client-side-setup-and-system-graphs.md): `SetupIsDeclared`,
  `ApplyOrder` and `SettingsAreDesiredState`.

Each superseded ADR carries a dated block naming this one (ADR 0068).

**Related:**
- the follower: ADR [0164](0164-the-tier-1-follower.md);
- the position on the commit: ADR [0165](0165-the-management-position-on-the-commit.md);
- the package and the vocabulary: ADR [0166](0166-varve-management-and-the-vocabulary.md);
- forwarding: ADR [0168](0168-write-routing-by-forwarding.md).

ADR 0167, the event-schema move, is part 2's.

**Amended 2026-11-10:** a start whose open fails is not a start; a member
whose open or write against the store fails holds off before it claims
again; and a declared dataset that did not open is reported by readiness,
not by the declaration's answer (points 12 and 13; see the end, "a start
that fails, the hold-off, and where it is reported";
[#251](https://github.com/Hafeok/Varve/issues/251)). Adds
`ClaimsHoldOffAfterAStoreFailure`.

**Amended 2026-12-08, filed unaccepted:** a dataset being opened is listed
`opening` and is not ready, and a dataset that failed stays `failed` while
its open is tried again (points 13 and 14; see the end, "a dataset being
opened is opening"; [#404](https://github.com/Hafeok/Varve/issues/404)).
Adds `ADatasetBeingOpenedIsListedOpening`.

## Context

Configuration and data share one API today:
- The dataset state and settings resources sit under `/datasets/{name}`, next
  to SPARQL and the Graph Store.
- Grants live in host configuration (ADR 0107). They are not versioned, not
  auditable, and cannot be declared and reviewed in a repository.

A team that runs Varve as its data store needs three things from its
configuration:
- It is declared in the application's repository and applied by CI.
- Drift is detectable.
- The question "who could read this graph on that date" has an answer.

Varve already has the machinery for all three in the log: positions, as-of
reads and conditional commits.

Several servers can form a fleet that shares one object store, with
active-active by dataset. Grants must therefore mean the same on every server.
Grants local to each server cannot guarantee that.

## Decision

**1. Two planes.**
- **The data plane:** SPARQL Query and Update, the Graph Store, commits,
  events and the service description, under `/datasets/{name}/`.
- **The management plane:** under `/manage/`. It covers:
  - datasets and their placement;
  - settings;
  - grants;
  - shapes and TBox bindings;
  - the standby opt-in;
  - dataset state, status and checkpoints;
  - the takeover request of the writer handover ADR.

  Event schemas join in part 2 (ADR 0167). The routes:
  - `GET /manage/datasets`;
  - `GET`, `PUT` and `DELETE /manage/datasets/{name}`, where `PUT` takes the
    dataset's declaration graph as TriG;
  - `…/state`, `…/settings`, `…/status`, `…/checkpoints` and `…/grants`;
  - `/manage/fleet`, `/manage/graphs`, `/manage/apply`, `/manage/sparql`,
    `/manage/system`.

  The old data-plane paths are removed, not aliased (ADR 0118's rule).
- **A token for each plane.**
  - A management route requires a token whose audience is
    `Varve:Auth:Management:Audience`, default `api://varve-manage`.
  - It also requires the **operator** role, or the **dataset-admin** role (an
    `admin` grant on that dataset) for that dataset's resources.
  - The data plane's audiences are `Varve:Auth:Audiences`, as before.
  - Each plane runs its own JwtBearer scheme and accepts only its own
    audience. A token whose `aud` names both planes' audiences is refused by
    both.
- **A second listener** is optional (`Varve:Manage:Urls`), so that network
  policy can isolate management. The default is one listener.

**2. Management state is a system dataset per fleet.**
- **The fleet** is the set of servers sharing one system dataset, on the
  fleet's store. A single server with the file backend is a fleet of one.
- **The system dataset is an ordinary Varve dataset internally:** one log,
  positions, as-of reads and the header chain.
  - It has no data-plane address.
  - It lives under the store prefix `_fleet/`, or `{DatasetsRoot}/_fleet/` on
    the file backend.
  - A dataset name must start with a letter or a digit (ADR 0093), so no user
    dataset can take it.
- **It has one writer at a time,** like every dataset.
  - `Varve:Fleet:Writer` decides who: `true`, `false`, or an instance name.
    An instance name is compared with the instance's own name
    (`Varve:ObjectStorage:Instance`, by default the host name), so that the
    pods of one StatefulSet share one configuration.
  - The writing instance claims the system dataset (ADR 0136).
  - Every other instance follows it as a tier-1 follower (ADR 0164) and never
    claims.
  - A fleet of one is its own writer whatever the key says.
- **A management write to a non-writer is forwarded** to the writer (ADR 0168).

**3. Grants are evaluated from the applied position.**
- A server authorises data-plane requests against the system dataset at the
  position its follower (or its writer) has applied.
- **Every data-plane response carries `Varve-Management-Position`.**
- **`Varve-Min-Management-Position: p`** asks for at least position p.
  - A server below p advances its follower once.
  - It answers `503 management-behind` only if it is still behind. The
    problem has members `position` and `appliedPosition`.
- **Readiness reports the lag** behind the system tail (point 12).
- **A commit records the management position** it was authorised under (ADR
  0165). The same position will decide, from part 2 on, which event-schema
  declarations render the commit's events.

**4. Declarations are TriG in the `varve:` vocabulary** (ADR 0166).
- Each dataset's declarations are one named graph of the system dataset,
  `varve:manage/dataset/{enc(name)}`.
- Fleet-wide declarations are `varve:manage/fleet`.
- Grants name principals as agent IRIs (`<issuer>#<sub>`), or as roles and
  groups from token claims.
- Graph sets are explicit IRIs, IRI prefixes, or an IRI template over the
  caller, which serves on-behalf-of users who own their graphs.
- The vocabulary reserves room for #14's classifier and key-store bindings.
- **Validation:**
  - code validates declarations in this milestone;
  - shapes ship alongside, with a property that shapes and code agree, once
    `Varve.Shacl` is on `main`;
  - switching to the shapes is SHACL part 2's decision.

**5. `apply` converges desired state.**
- **The plan.** `varve apply --plan <files…>` reads the declaration files,
  canonicalises them with RDFC-1.0, diffs them against the graphs they own at
  the current system position, and prints the diff with that position and
  each owned graph's version.
  - A file owns every graph it names, whole.
  - `--out` saves the plan.
  - `--exit-code` exits 2 on a non-empty diff, which is the drift check CI
    runs.
- **The commit.** `varve apply` commits the replacement of each owned graph as
  one commit, `POST /manage/apply`, under `Varve-If-Graphs-Match` naming the
  owned graphs at the plan's versions.
  - Applies to disjoint graphs never conflict.
  - Applies to the same graph conflict, and one is refused.
  - A saved plan whose versions are stale is refused (`412`).
- **Authentication.** CI authenticates by workload identity federation: the
  CLI exchanges a client assertion (a federated token file, or GitHub
  Actions' OIDC token) for an access token. There are no keys.
- **`varve setup apply`** (ADR 0130) keeps its name and its data-shaped
  meaning. The two commands never share one.

**6. Imperative management is the same commits.**
- `PUT` and `PATCH` on management resources take TriG under `If-Match`, the
  resource graph's version.
- They write the same graphs, so drift from them shows in the next plan.

**7. Bootstrap and break-glass.**
- **Host configuration holds only the bootstrap operators,**
  `Varve:Manage:BootstrapOperators`: agent IRIs or role values. They are
  always operators.
- **The first writer of an empty system dataset records the set** in
  `varve:manage/bootstrap`.
- **A mismatch fails readiness.** A server whose configured set differs from
  the recorded one reports `bootstrap: mismatch` and is not ready, so the
  fleet cannot silently disagree about who reaches management.
- **Changing the set is an explicit system commit.** The writer, started once
  with `--record-bootstrap`, records its configured set.

**8. Degraded mode.**
- **Without a system writer, management writes are unavailable.** A forwarded
  one is `503 unavailable` with reason `writer-unreachable` (ADR 0168).
- **Recovery:** the orchestrator's restart now, and handover once Replication
  lands.
- **The data plane keeps serving,** under the grants at the last applied
  position. Management being unavailable never stops data.

**9. Embedded hosts have no management plane.** They set settings and
scopes in-process, through the store's and the protocol's APIs. `DatasetSetup`
is a client of a server.

**10. `DatasetSetup` keeps data-shaped work.**
- **What stays in the dataset:** seed data, data migrations, and the setup
  graph that records them, under `varve setup apply`.
- **What leaves `DatasetSetup` and its file:** a dataset's existence and
  storage, and its settings. They are management declarations now.
- **How settings converge.** Settings stay a commit kind of the data dataset
  (ADR 0021), because the store needs them in its own log. The dataset's
  writer converges them: when the declarations at its applied management
  position differ from the dataset's settings, it commits a `Settings` commit
  carrying that position (ADR 0165).
- **Event schemas stay in the catalogue graphs until part 2** (ADR 0167). In
  this release, the code validator refuses event terms in a management graph,
  with a message that names part 2.

**11. Write routing by forwarding.** Any instance accepts a write and forwards
it to the writer of its dataset (ADR 0168).

**12. Placement, by events.**
- **Who writes a dataset.** `varve:placedOn "<instance>"` names it, by default
  the system writer's instance. An instance claims the datasets placed on it,
  if its `Writer` key lets it claim at all.
- **Every other instance follows the dataset** and forwards its writes.
- **A placement change works by events, never by time.**
  - When the old writer's applied management position shows the change, it
    abdicates: it releases the epoch with the reason `placement`.
  - The newly placed instance claims after it observes that release.
  - A write in flight across the change is answered, or refused with `503`,
    by the old writer. A forward made after the release reaches the new
    writer.
  - An instance takes its new role by opening it first, then releasing the
    old one, so a request always finds one of them.
  - At start, an instance claims what is placed on it whatever the record
    says, fencing any predecessor: after a crash, the orchestrator's restart
    is the recovery.
- **An idle system writer** reads its writer record on the interval, so a
  second claim of the system dataset shows in its readiness without a write.

**13. Readiness.**
- `/health/ready` gains a `management` object: role (`writer`, `follower` or
  `superseded`), epoch, applied position, lag and bootstrap state.
- Each dataset entry gains its role and lag.
- An instance is not ready when:
  - its system role is `superseded`;
  - its bootstrap is `mismatch`;
  - its management lag exceeds `Varve:Fleet:AllowedLag`;
  - a dataset fails ADR 0113's rule.

**14. A dataset's state is declared.**
- **Open or closed is a declaration,** `varve:closed`, in the dataset's
  graph. `PUT …/state` with `{"state": "closed"}` commits it, and every
  instance converges to it, so a fleet never disagrees about whether a
  dataset serves.
- **A dataset is deleted by removing its declaration,** `DELETE
  /manage/datasets/{name}`, only once it is declared closed (`409
  dataset-open` before). Its writer deletes its storage when it next
  converges; the other instances release what they held.
- **A `PUT` of a dataset is idempotent.** It replaces the graph, and the
  same declaration again commits nothing. `dataset-exists` is gone with the
  imperative create.
- **A system dataset with no root and no store** is in memory: a fleet of
  one whose declarations last as long as the process. The server logs it at
  start.
- **A file or memory dataset placed on another instance** is not held here.
  Reads and writes for it are answered as for a dataset this instance does
  not serve: a file is one machine's.
- **`/manage/sparql`** is the operator's. A query reads the system dataset.
  An update is checked by the code validator, and goes to the system writer
  like every management write.

## Alternatives considered

- **`307` to the writer's advertised URL.** Superseded by point 11, as ADR
  0168 says.
- **Grants in host configuration, as today.** They are unversioned and
  unauditable, and they can differ between servers in a fleet.
- **Grants in a graph of each data dataset.** Anyone who reads that graph
  reads the grants, and the grants travel with the data into copies.
- **A system dataset per server, with a fleet later.** Refused by the
  maintainer. Per-fleet consistency would then arrive as a migration of grant
  state.
- **YAML declarations mapped to RDF.** The system dataset stores RDF, so a
  mapping layer is one more thing to keep consistent. Shapes validate TriG
  directly.
- **Synchronous grant propagation, where the writer waits for every server.**
  Fleet membership is not declared, and management writes would wait for the
  slowest server. `Varve-Min-Management-Position` gives the guarantee to the
  client that needs it.
- **Placement changed on restart only.** Simpler, but a placement change would
  need a coordinated restart. Abdication is an event the old writer already
  knows how to make (ADR 0136 point 6).

## Consequences

- **The milestone builds a tier-1 follower before Replication** (ADR 0164).
- **Breaking changes before 1.0:**
  - the admin routes move to `/manage/`;
  - `Varve:Datasets` and `Varve:Auth:Datasets` are refused at start, and
    `varve apply --from-config` prints the TriG that replaces them;
  - `DatasetSetup.Storage` and `DatasetSetup.Settings` are gone, and the setup
    file's `storage` and `settings` keys are refused;
  - `Varve:Auth:Server:Admin` becomes `Varve:Manage:BootstrapOperators`.
- **The gate:**
  - plan and apply are idempotent;
  - a stale saved plan is refused;
  - disjoint applies never conflict, and same-graph applies do;
  - over generated grant histories, no data-plane response at management
    position p exposes a graph the grants at p forbid;
  - the minimum-position header is honoured;
  - as-of grant queries equal the grants in force;
  - each plane refuses the other's tokens;
  - a bootstrap mismatch fails readiness;
  - the data plane keeps serving with the system writer killed;
  - a mistaken second writer shows in readiness and in the epoch history;
  - a two-server fleet on Azurite and on RustFS runs the suite, with writes
    forwarded.
- **What changes with it:**
  - the problem catalogue, the operator guide, the Entra guide and
    `deploy/azure/`;
  - `Varve.Aspire`;
  - the learning track's multi-tenancy chapter;
  - the Web UI's console;
  - Replication's takeover route;
  - #14's bindings.

## Checks

- **Checked against the accepted ADRs** (0001–0147). It supersedes the
  rulings listed under Status, each with a dated block in its ADR. It also
  touches:
  - **0021** (settings stay a commit kind);
  - **0075** and **0136** (the system dataset's writer is claimed like any);
  - **0091** (the `IAccessScopes` seam stays, its implementation moves);
  - **0105** (the CLI gains `apply`);
  - **0115** (new keys; the removed ones refused);
  - **0119** (new problem types);
  - **0125** and **0126** (`Varve-If-Graphs-Match` on the system dataset).

  No other conflict.
- **Layer ownership.**
  - `Varve.Management` (4): the model, the validator, the grants, the plan.
  - `Varve.Protocol` (5): the routes, the headers, the forwarder.
  - `Varve.Server` (6): the fleet, the configuration, the composition.
- **Analyzer rule.** None new.
- **Open questions owned.** None. Event schemas are ADR 0167's (part 2).

## Amendment, 2026-10-27 — the writer set's start rule and placement events; readiness

Filed by Replication part 1 (#165), unaccepted until the maintainer accepts
it (ADR 0066). Ruled in [ADR 0180](0180-warm-standbys-and-the-writer-set.md).

- **Point 12, for a dataset with a writer set** (`varve:standbyOn`, which needs
  `varve:automaticHandover true`):
  - placement is acted on as a change between consecutive declarations, never
    as a state;
  - at start, a member claims only an empty or released record when it is the
    preferred writer, a record it holds itself, or one a non-member holds.

  Every other dataset keeps point 12 unchanged.
- **Point 13.** A dataset entry gains `position`, and for a standby `tailing`
  and `warm`. `role` may be `standby`. A standby that is not warm stays ready.

## Amendment, 2026-11-10 — a start that fails, the hold-off, and where it is reported

Filed by the session for
[#251](https://github.com/Hafeok/Varve/issues/251), which asked for the fix
and for one of two ways to report it, recorded here. The hold-off was ruled
by the maintainer on 2026-11-10, in that session, after the fix showed what
it cost without one. It adds one ruling to the ledger,
`ClaimsHoldOffAfterAStoreFailure`, accepted on #252 on 2026-11-10 at the
maintainer's word, by his delegate (ADRs 0066 and 0239). The rest adds detail to points 12 and 13.

**What happened.** Found in preview.19's release run
([#202](https://github.com/Hafeok/Varve/issues/202#issuecomment-6687786124)).
A member of a writer set marked a dataset started at its first decision,
whatever became of the open that decision asked for. When that open failed,
later rounds no longer applied the start rule (ADR 0180 point 3). They stood
by for a dataset nobody had created, and every write was `503 unavailable`,
reason `no-writer`, until the process restarted. The failed open wrote no
log line.

**Point 12: a start is decided once the dataset is open.**
- A member's start is decided when the dataset is open in this process, as
  its writer or as a standby. An open that fails leaves the dataset
  unstarted.
- Each later round that is not held off (below) applies the start rule
  again, to the writer record as it is then. The member claims if the rule still says so: the record is empty
  or released and it is the preferred writer, or the record names it, as it
  does when the claim got through and the log's first write did not. It
  stands by if another member took the dataset meanwhile.
- So a store that fails at a dataset's first open delays the dataset, by
  the failure and at most one hold-off after it, and never needs a restart.
- The start rule itself, and a dataset without a writer set, are unchanged.
  A dataset without one was already tried again every round.

**Point 12: the hold-off.** A member whose open or write against the store
fails for a dataset holds off before it claims that dataset again.
- **Why.** A start decided again every round is a claim every round, for as
  long as the store fails. Each claim that gets through takes an epoch, over
  the member's own unreleased one, and adds a line to the writer record's
  history. Without a hold-off the fleet test's record showed thirteen claims
  in twenty seconds.
- **The figures.**
  - The first wait is **one claim round**, `Varve:Fleet:FollowInterval`,
    one second by default.
  - It **doubles with each failure in a row**, to a cap of **30 seconds**.
  - **Jitter:** each wait is drawn evenly between half its step and all of
    it, so members that failed together do not claim together. At the cap a
    wait is 15 to 30 seconds.
  - **At least one whole round is sat out,** however short the wait: the
    round after a failure never claims. Another member that reads the same
    record has a round of its own to claim in first.
  - **A successful open as the writer resets it.** The next failure waits
    one round again. An open as a standby does not reset it.
- **What it holds off.** A claim at start, the preferred writer's open after
  a release for placement, and a claim in place of a release. A held member
  claims nothing in that round, and does not stand by in place of a start.
  It applies to a dataset in an object store, with a writer set or without,
  and to a standby's claim of the system dataset.
- **What it does not hold off.** A takeover request is an explicit act (ADR
  0179 point 6), and is answered whatever the hold-off. Tailing, reads and
  forwarding go on.
- **What counts as a failure.** An open as the writer that does not leave
  the dataset open, and a claim in place that throws. A claim another member
  won is not one.
- **The rate a failing store sees.** With one-second rounds the waits step
  1, 2, 4, 8, 16 and then 30 seconds, less the jitter, so the cap is reached
  at the sixth failure, about half a minute in. From then on the store sees
  one claim every 15 to 30 seconds from each member that fails against it.
- **It is per member and per dataset, and in memory.** A restart starts
  again at one round.

**The failed open is logged.** A writer's open that fails is a warning,
once: the dataset, the epoch the open had taken, or that it had taken none,
the hold-off now in force, and the failure with its cause, which for a
store's write names the object and the status the store answered. Each later
attempt that fails is logged at debug, until the dataset has been open
again. A follower waiting for its writer to create the dataset is not a
failure, and logs nothing.

**Point 13: readiness reports it, and the declaration's answer does not.**
The issue offered two places. Readiness is chosen.
- `/health/ready` lists a declared dataset that did not open as `failed`,
  with its `reason`, and the instance is not ready (ADR 0113's rule, as
  before). The reason now carries the failure's cause, so it names the
  request and its status. It turns `ready` when a later round opens it.
- `PUT /manage/datasets/{name}` keeps answering for what it did: the
  declaration is committed, at the system position it returns.
- **Why not the answer.**
  - The declaration is committed by the system writer. The dataset is opened
    by the instance it is placed on, which is often another one. An answer
    that reported the open would be right only when the two are the same
    instance.
  - A dataset is declared and every instance converges to it (point 4). The
    declaration's answer has never waited for, or reported, convergence. A
    `PUT` through a follower is answered before the follower has applied it.
  - Readiness is already where each instance reports each dataset's state,
    and it is what an orchestrator reads.
- **A dataset this instance released for a store or disk failure is
  reported `degraded`.** Each dataset's entry gains
  `"degraded": {"reason", "releases", "since"}`: the reason of this
  instance's last release for `storage-error` or `local-disk-error`, how
  many such releases it has made in a row, and when the first was. It is
  information, as `spill` and `cache` are (ADR 0179 point 6), and never
  makes the instance unready.
  - **Why.** `spill` is reported only while the open writer's last spill
    failed. An instance that is alone and whose disk fails cycles: it
    releases for `local-disk-error`, stands by through its hold-off, claims
    in place, which succeeds and resets the hold-off, and writes until its
    memtable passes the bound again (ADR 0180's amendment of 2026-11-10).
    Between the release and the next failed spill, readiness said nothing.
  - **When it ends.** Once this instance has written the dataset for 30
    seconds, the hold-off's cap, with no spill failing. Standing by never
    ends it, and neither does a claim. So it stands through every round of
    the cycle, with `releases` counting them.
  - **What it does not say.** It records what this instance did. A standby
    that released for `storage-error` and never writes the dataset again,
    because another member took it, stays `degraded` until it restarts.
- A client that declares a dataset and writes to it at once reads
  `Varve-Min-Management-Position` on `GET /manage/datasets`, which lists
  each dataset's `state` and `reason` on the instance asked, or retries the
  write.

**Tests.**
- **`ClaimHoldOffTests`,** over a clock the test moves and jitter it draws,
  for rounds of 50 ms to 5 s. A member that claims whenever it is not held,
  against a store that fails every claim for an hour:
  - each wait is at least half its step and at least two rounds, and at most
    its step, to the round that follows it;
  - the last half hour sees a claim every 15 to 30 seconds;
  - one success puts the next failure back to one round.
- **The fleet suite,** on both stores, through a proxy that fails a
  dataset's writes while it is declared: every write under its prefix, and
  its log's writes alone, so that the open fails holding an epoch. In each:
  - the declaration is answered success;
  - readiness reports the dataset `failed` with the request and its status;
  - the log has one warning naming the epoch;
  - after the proxy recovers a write is committed with no restart.

  With the log's writes failing for twenty seconds, the record counts at
  most eight claims. With the hold-off removed it counted thirteen. With
  the start fix removed, both cases fail with `no-writer`.
- **`OwnReleaseTests`,** over a moved clock: twenty cycles of a release for
  `local-disk-error`, the hold-off, the claim and the writing with spills
  failing again, `degraded` at every round with the releases counted; then
  thirty seconds of clean writing end it. The fleet's storage-error
  abdication asserts the entry on the releaser, `storage-error` with one
  release, and its absence on the member that took over. The
  `local-disk-error` reason is not forced on a real store: the suite has no
  way to fail a server's local disk.
- **The capped rate is not shown on a real store.** Reaching the cap from
  the fleet tests' 200 ms round takes about a minute of failures, and two
  capped waits another minute. The clock test holds the figures, and the
  fleet test holds that the server asks it.

**Checked against the accepted ADRs.**
- ADR 0180 point 3 (the start rule) and ADR 0113 (readiness) are applied as
  they stand.
- ADR 0136 point 7 reads a run of `restart` claims in the epoch history as a
  deployment error. A writer whose open fails after its claim does leave
  such a run, now at the hold-off's rate. It was one claim before, and a
  dataset that never opened.
- ADR 0179 point 6's takeover request is not held off.

## Amendment, 2026-11-20 — a replica is followed, and a promotion is answered

Filed by Replication part 2 (#166) under [ADR 0185](0185-promotion-across-copies-and-the-lineage-record.md), unaccepted (ADR 0066), and accepted by the maintainer on 2026-11-24.

- **A member placed on a replica follows it.** It reads the lineage before
  it decides, and the start rule does not run while the lineage says
  `replica`.
- **That is not a store failure.** The claim hold-off is not entered, and
  nothing is logged as a failed open.
- **The lineage is read once per dataset when an instance first meets it,**
  and once a round only while it says `replica`. An ordinary dataset pays
  one request at start.
- **A promotion is answered whatever the hold-off,** by the instance that
  receives it, as a takeover is.

**The ledger.** No ruling changes. The rulings are in ADR 0185's set.

## Amendment, 2026-12-08 — a dataset being opened is `opening`

Ruled by the maintainer on [#404](https://github.com/Hafeok/Varve/issues/404),
2026-12-08: a new `opening` state, listed as such and counted by readiness as
not ready with a reason, not `closed` with a reason. Filed unaccepted by a
cloud session for #404 (ADR 0066).

**What was wrong.** An instance listed a declared dataset `closed` while it
opened it, and readiness counted `closed` as ready. That held for its first
open, which may wait up to `Varve:Lease:WaitFor` for a lease another process
holds (ADR 0116), and for each retry of a dataset that had failed, which
released the entry before it tried again. So an instance whose only dataset
could not open answered `200 ready`, against ADR 0113 point 2, which already
names `opening` among the states that are not ready and keeps `closed` for a
dataset that is closed.

**The rulings.**
1. **`opening` is a dataset state** (`DatasetState.Opening`), beside `open`,
   `closed` and `failed`. A declared dataset that this instance is opening,
   and that has neither opened nor failed here since it last held nothing,
   is `opening`. Its reason says it is being opened, and for a file dataset
   that it may be waiting for a lease another process holds.
2. **Readiness lists it `opening`, with that reason, and is not ready.**
   Point 13's rule and `ReadinessIsEveryDatasetOpenAndWithinLag` are applied
   as they stand: a dataset being opened is not open.
3. **`closed` is a dataset declared closed** (point 14), **or placed on
   another instance** and so not served here (role `elsewhere`). Neither is
   opened here, so neither is ever `opening`.
4. **A dataset that failed stays `failed`,** with its reason, while its open
   is tried again; it is not `opening` again until it has opened or been
   closed.
5. **A standby** (ADR 0180) is `opening` only while its own open runs, and
   `open`, in the role `standby`, while it follows the writer.

**What this does not change.** The declarations, the transitions an
operator makes, and the state resource's `PUT` (`open` or `closed`) are as
they were. `opening` is reported, never declared.

**Code and tests.** `OpenDatasets` (`Entry.BeginOpening`, set before an
attempt on the listed entry, and on a staged one), `Readiness` and
`AdminEndpoints.StateName`. `ManagementTests` holds a first open on a signal
and reads the list and readiness. `StandbyStateTests` holds a standby's first
open the same way, and shows it `open` while it follows. Both hold the
attempt at `OpenDatasets.Opening`, a test seam, null in production.
