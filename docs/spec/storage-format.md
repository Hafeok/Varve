# Storage format

Format specification, **version 1**.

Status: written by milestone 6a with [ADR 0072](../adr/0072-format-version-1.md),
which is the reasoning; this document is the layout. `log/` is version 1.
`derived/` is **derived format version 4** since milestone Object storage
(ADR 0139): a checkpoint is a chain of extent sets named by a catalog (§7.5,
§7.6); every older kind keeps version 3's layout. Since #133 an **extent** is
written as **version 5** (ADR 0177): its rows within are a thirteenth key
section and its positions are fixed-width columns beside its keys, so a read
inside its window seeks it; every other kind is still written as version 4,
and a version-4 extent is still read. Version 3 (milestone 7b,
ADR 0109: a run carries a filter over its terms' hashes after its hash index)
is read as before, its full checkpoints with it. Version 2
(milestone 6c, ADRs 0079 and 0080: runs carry the dictionary's entries, and
keys are compressed in their blocks) is read as before, with no filter; a
derived file of version 1 is a cache miss. **Version 1 of `log/` is
frozen from the first prerelease tag that writes it** (`v0.1.0-preview.1`, ADR
0029), and from then on every version of Varve reads it. `derived/` carries its
own version and is **not** read forever: a derived file this build does not
read is a cache miss and is rebuilt (ADR 0072).

Scope: the bytes of a dataset directory. The state machine they encode is
[`log-and-projection-model.md`](log-and-projection-model.md) (version 1.5); the
storage contract that writes them is ADRs 0018, 0040 and 0071.

## 1. Conventions

- Integers in headers are **little-endian and fixed-width**. `u8`, `u16`, `u32`,
  `u64`; `i64` is two's complement.
- Inside bodies, `uleb` is an unsigned LEB128 varint: seven bits per byte, least
  significant group first, high bit set on every byte but the last. A value
  takes at most 10 bytes, and a non-minimal encoding (a trailing `0x80`-group
  that adds nothing) is refused.
- `bytes(n)` is `n` raw bytes; `lbytes` is a `uleb` length and that many bytes.
- `hash` is SHA-256, 32 bytes. "Self-hash" is the SHA-256 of the header bytes
  before it.
- A **dataset id** is 16 bytes in RFC 9562 order — the order a GUID is written
  as text (`Guid.TryWriteBytes(…, bigEndian: true)`).
- **Genesis** is `SHA-256("Varve log, before position 1")` over the UTF-8 bytes,
  the `prev` of position 1 and the header hash "before" a dataset's first
  commit.
- Reserved bytes are written zero and checked zero.

## 2. The directory

```
<dataset>/
  log/
    MANIFEST
    00000000.seg
    00000001.seg
    …
  derived/
    .gitignore          "*", written at open when it is not; not flushed
    LOCK                the lease (ADR 0075), held open; not a blob
    LOCK.owner          who holds it, for the refusal's message; not a blob,
                        not flushed
    checkpoints/<P>
    checkpoints/<P>.graphs   the graph-version index at P (ADR 0125)
    index/state
    index/graphs        the graph-version index at its position (ADR 0125)
    index/runs/<from>-<to>.<n>
    index/commits/<from>-<to>.<n>   the commit index (ADR 0089)
    bulk/<head>/…       a bulk load's spills (ADR 0081), deleted when it ends and on open
```

Segment file names are the segment id in eight decimal digits. Positions in
derived names are twenty decimal digits. Files ending `.tmp` under `derived/`
are unpublished writes and are deleted on open.

### 2.1 Reserved: `proof/`

The name **`proof/`**, beside `log/` and `derived/` (a directory on the file
backend, a prefix under the dataset's prefix in an object store), is
reserved for log checkpoints: hash tiles and write-once checkpoints over the
commits, which #292 proposes for a minor after 1.0 (ADR 0216, amended
2026-11-18). In format 1:

- **Nothing writes there.** No build of format 1 creates `proof/` or
  anything under it.
- **Every reader ignores it.** A dataset with a `proof/` is a format 1
  dataset, and its `log/` and `derived/` read as they would without it: open
  for read and for write, a follower, maintenance and retention, `varve
  storage`, `Dataset.ShipAsync` and an open of a restored copy. Each names
  what it reads, so none lists `proof/`.
- **Nothing deletes, moves or rewrites it**, nor anything under it, whatever
  it holds and whatever format it is in. Deleting the dataset removes it with
  the rest, as the dataset's own.
- **A copy of the directory carries it**, as it carries everything; a
  restore is that copy, opened. `Dataset.ShipAsync` names what it copies, the
  log and one checkpoint of `derived/`, and does not carry `proof/`; whether
  a copy does is for the release that defines `proof/` to say.

A version of Varve that writes `proof/` will specify it here. Until then its
content is unspecified, and a format 1 reader never looks.

## 3. `log/MANIFEST` — 96 bytes, written once

| Offset | Size | Field |
|---:|---:|---|
| 0 | 4 | magic `VRVM` |
| 4 | 2 | format version, `1` |
| 6 | 2 | reserved |
| 8 | 16 | dataset id |
| 24 | 2 | inline set version, `1` (§8) |
| 26 | 2 | hash algorithm, `1` = SHA-256 |
| 28 | 4 | reserved |
| 32 | 32 | creation settings hash: SHA-256 of bytes 24–31 |
| 64 | 32 | self-hash of bytes 0–63 |

The manifest is written before any segment exists. A directory with no valid
manifest and no segments holds no dataset; one with segments and no valid
manifest is refused as damaged. A format version above those a build reads is
refused with a message naming the version found and the versions read.

## 4. Segment — `log/NNNNNNNN.seg`

A segment is a **header**, then **records**, then, once sealed, a **trailer**.
A record never spans two segments; a commit's records may.

### 4.1 Segment header — 104 bytes

| Offset | Size | Field |
|---:|---:|---|
| 0 | 4 | magic `VRVL` |
| 4 | 2 | format version, `1` |
| 6 | 2 | reserved |
| 8 | 16 | dataset id |
| 24 | 4 | segment id |
| 28 | 4 | reserved |
| 32 | 8 | first position: the readable head + 1 when the segment was created |
| 40 | 32 | the header hash of the commit at *first position − 1*, or genesis |
| 72 | 32 | self-hash of bytes 0–71 |

### 4.2 Record header — 128 bytes

| Offset | Size | Field |
|---:|---:|---|
| 0 | 4 | body length |
| 4 | 1 | commit kind: `0` Data, `1` Erasure, `2` Settings |
| 5 | 1 | flags: bit 0 is the **closing flag**; other bits zero |
| 6 | 2 | reserved |
| 8 | 8 | position of the commit this record belongs to |
| 16 | 4 | index of the record within its commit, from 0 |
| 20 | 4 | reserved |
| 24 | 32 | `prev`: the header hash of the commit before, or genesis |
| 56 | 32 | SHA-256 of this record's body |
| 88 | 8 | reserved |
| 96 | 32 | self-hash of bytes 0–95 |

### 4.3 Record body and commit body

A commit's **body** is the concatenation of its records' bodies, except that the
closing record's body ends with the **commit header** and its length:

```
closing record body = body tail ‖ commit header ‖ u32 commit header length
```

The body is a sequence of **chunks**, which may span record boundaries:

| Field | |
|---|---|
| `u8` tag | `1` allocations, `2` asserted quads, `3` retracted quads |
| `uleb` count | entries in this chunk |
| entries | `count` term entries (tag 1) or quads (tags 2, 3) |

Tags appear in non-decreasing order; a tag may repeat, which is how a writer
streams a section whose size it does not know yet. Asserted quads, and
retracted quads, are each in ascending `(s, p, o, g)` order across all their
chunks. A quad is four `uleb` ids, `s p o g`.

**`content`** is the SHA-256 of the commit body.

### 4.4 Term entry

| Field | |
|---|---|
| `uleb` id | the id allocated |
| `u8` kind | below |

| Kind | Then | Id class |
|---:|---|---|
| `0` IRI | `lbytes` UTF-8 | canonical |
| `1` blank node | nothing | blank |
| `2` literal | `lbytes` lexical form, `lbytes` datatype IRI (empty for a simple literal and for a language-tagged one), `lbytes` language tag, `u8` base direction (`0` none, `1` ltr, `2` rtl) | canonical |
| `3` triple term | `uleb` subject, `uleb` predicate, `uleb` object ids, each allocated earlier | canonical |
| `4` private | `bytes(16)` key id, `bytes(32)` synthetic IV `V`, `lbytes` ciphertext over the whole term encoding (ADR 0074) | private |

Within a commit, allocations are in ascending id order per class, and each id
is the class counter plus one.

### 4.5 Commit header

Fixed-width fields; two counted lists.

| Size | Field |
|---:|---|
| 2 | format version, `1` |
| 1 | kind |
| 1 | reserved |
| 8 | position |
| 8 | timestamp, `i64` UTC ticks (100 ns since 0001-01-01) |
| 8 | agent id, or 0 |
| 8 | cause id, or 0 |
| 8 | graph scope id, or 0 |
| 8 | the dictionary's canonical counter after this commit |
| 8 | the dictionary's blank counter after this commit |
| 8 | the dictionary's private counter after this commit (zero until erasure mode) |
| 4 | attachment count `n` |
| 8·n | attachment ids |
| 4 | kind payload length `m` |
| m | kind payload (§4.6) |
| 32 | `prev` |
| 32 | `content` |

The commit's **header hash** is the SHA-256 of these bytes. It is the next
commit's `prev` (I6).

### 4.6 Kind payloads

| Kind | Payload |
|---|---|
| Data | empty |
| Settings | `u8` field count, then per field `u8` field id and `u8` value: field `1` default access scope (`0` AllHistory, `1` Current); field `2` erasure mode (`0` off, `1` on), reserved (ADR 0074) |
| Erasure | `bytes(16)` key id (ADR 0074) |

### 4.7 Trailer — 104 bytes, at the end of a sealed segment

| Offset | Size | Field |
|---:|---:|---|
| 0 | 4 | magic `VRVT` |
| 4 | 2 | format version, `1` |
| 6 | 1 | status: `1` closed, `2` tail abandoned by recovery |
| 7 | 1 | reserved |
| 8 | 16 | dataset id |
| 24 | 4 | segment id |
| 28 | 4 | reserved |
| 32 | 8 | the readable head at the end of this segment |
| 40 | 32 | its header hash, or genesis |
| 72 | 32 | self-hash of bytes 0–71 |

A trailer is recognised by reading the last 104 bytes of the file. Records end
where the trailer begins.

## 5. Reading the log

Segments are read in ascending id, from segment 0, keeping the **readable
head** `H` and its header hash `h` (initially 0 and genesis).

**A segment header continues the chain** when its magic, version, dataset id,
segment id and self-hash verify, its first position is `H + 1`, and its hash
field is `h`. A header whose magic and self-hash verify but which names another
dataset or another segment id is a foreign segment and **refuses**. A header that
does not verify at all — a crash while the segment was being created — makes
the segment **open-ended, holding a torn tail and nothing else**; if a record
header verifies anywhere after it in the file, or the file ends with a closed
trailer, the log is **refused**, since a segment's header is flushed before
its first record.

1. **Records.** Within a segment, a record is read when its header's self-hash
   verifies, its body fits before the end (or the trailer), and its body hash
   verifies. Its position must be `H + 1`, its `prev` must be `h`, and its index
   must be the number of records pending for that position, with the same kind
   — except that the first record of a segment may have index 0 while records
   of its position are pending from the segment before, which **restarts** the
   commit: recovery abandoned it at a seal and began again;
   a record with the closing flag closes the commit, whose header must verify
   against the pending records (§4.5), and `H` and `h` advance. A verified
   record that breaks one of these rules **refuses** the log.
2. **Torn tail.** The first record that does not verify ends what the segment
   holds; the commit it belongs to, and any pending records, are discarded.
   **Except:** when, anywhere after it in the same segment file, a record
   header verifies whose position is above `H + 1`, the log is **refused** — no
   crash produces a later commit after an earlier one that was not flushed, and
   a copy takes each file as a prefix. Every offset is looked at, since a broken
   length says nothing about where the next record starts. Bytes of a later
   segment do not count: a copy may take two files at different moments
   (specification 1.5, I6). **The write window** (specification 1.7, ADR
   0124): a record of a later position that starts less than **4 MiB**
   (`WriteWindowBytes`) after the start of the record that does not verify is
   not evidence, since the commits of one batch share a flush and a power loss
   may keep a later one; the writer never puts more than that many bytes of
   records of two or more commits into one flush. **A follower reads with a
   window of 0** (specification 1.10, ADR 0164): in a copy, any later record
   is evidence, and the log is refused.
3. **Closed trailer.** The segment must end exactly at a record boundary with no
   torn bytes, and the trailer's head and hash must equal `H` and `h`. The next
   segment must exist with the next id and continue the chain, or, if no later
   segment exists, the log ends. Anything else **refuses**. Records pending at a
   closed trailer continue in the next segment.
4. **Abandoned trailer.** The segment may end with a torn or unclosed tail,
   which is discarded; the trailer's head and hash must equal `H` and `h`.
   Records after the position the trailer names are not read (specification
   1.7): the recovery that sealed the segment discarded them, and a member of
   a torn batch may carry a record header that verifies over a body that does
   not. The
   next segment, if any, must continue the chain.
5. **No trailer.** The segment is open-ended. Every later segment whose header
   does not continue the chain and whose first position is above `H + 1` is
   **abandoned** (it was written beyond the point where this copy of the
   directory was taken); the first that continues resumes the walk. A later
   segment whose header verifies, does not continue, and claims a first position
   at or below `H + 1` is a different history and **refuses**. A later segment
   whose header does not verify is abandoned, unless a record header verifies
   after it in the file, which **refuses** as above. A segment without a trailer
   whose bytes after its last record are exactly a trailer's length and agree
   with this segment's trailer in two of magic, dataset id and segment id is a
   sealed trailer that was changed, and **refuses** when a later segment exists:
   the next segment is created only after the trailer is flushed.

**On open, recovery** makes the next commit safe to write:

- if the segment the walk ended in has no trailer and holds a discarded tail, it
  is given an **abandoned** trailer if it is the newest segment;
- the newest segment, if it is not the one the walk ended in, is sealed by the
  backend;
- the next commit starts a **new segment** whose header continues from `H` —
  except when the walk ended in the newest segment, with no trailer and nothing
  discarded, which then remains the active segment.

Recovery writes nothing else, and rewrites nothing.

## 6. Writing the log

- A commit's records are appended to the active segment. When the next record
  would take the segment past the segment size, the segment is sealed — its
  trailer appended with status closed, and flushed — and a new segment created,
  whose header is written and flushed before the first record goes in. A
  segment holding only its header takes the next record whatever its size.
- The segment is flushed once per commit, after the closing record (ADR 0013).

## 7. `derived/`

A derived file is written as a stream, so what describes it comes last: its
**contents**, then its **directory**, then the **derived header**, which is the
file's last 160 bytes. A file is published by a temporary file and a rename
(ADR 0071, ADR 0073), so a reader never sees one half written. It is flushed
before the rename unless its own header says version 6 of a checked kind
(§7.1): such a file verifies every block before it is used, and a reader that
does not read version 6 finds it a miss, so a power loss that tears it costs a
rebuild, never an answer (ADR 0213).

### 7.1 Derived header — the last 160 bytes

| Offset | Size | Field |
|---:|---:|---|
| 0 | 4 | magic `VRVD` |
| 4 | 2 | derived format version: `6` for a checked kind, `5` for an extent, `4` for the others; `2` to `4` are read (§7.2), `4` for an extent (§7.5), and `4` for a set's dictionary and commit index (§7.5) |
| 6 | 2 | kind: `1` run, `2` checkpoint, `3` projection state, `4` commit index, `5` graph-version index, `6` extent, `7` extent dictionary, `8` catalog, `9` checked envelope (§7.7) |
| 8 | 16 | dataset id |
| 24 | 8 | from position: a run or a commit index blob covers the commits after it; 0 for the others |
| 32 | 8 | to position |
| 40 | 32 | the header hash of the commit at *to position* |
| 72 | 8 | directory offset |
| 80 | 8 | directory length; the directory ends where the header begins |
| 88 | 32 | SHA-256 of the directory |
| 120 | 8 | reserved |
| 128 | 32 | self-hash of bytes 0–127 |

The **checked kinds** are `1`, `2`, `4`, `7` and `9`; they are written in
version 6 (ADR 0213), where every block of the file has a 64-bit check (§7.5's
check function) and a block is verified before any byte of it is used. A
version-6 file is laid out as its kind's version-4 file, with the checks
added where each section says.

A derived file is used only if its header and directory verify, its version is
one this build reads — 6 for a checked kind, 5 or 4 for an extent, 2 to 4 for
the unchecked kinds — its kind is the one expected, its dataset id is the
log's, and its *to position*'s header hash is the log's. Otherwise it is a
cache miss. A run, checkpoint or local commit index below version 6 is a miss
(ADR 0213 point 7); a set's dictionary and commit index are read in version 4
too, since an object store's followers of an earlier build read them, and
then they are unchecked. A block found damaged after the file was opened is a
miss too: that part of the read is answered from the log, and the set is
written again by the writer (ADR 0213 point 4).

### 7.2 Runs and checkpoints

A **quad key** is four `u64` ids in the order's permutation. The six orders
are `SPOG`, `POSG`, `OSPG`, `GSPO`, `GPOS`, `GOSP`, numbered 0–5 (ADR 0041). A
run has twelve **key sections**, in this order: for each order, its asserted
keys, then its retracted keys, each ascending. After them comes its **term
section** (ADR 0079): the dictionary entries of the canonical ids its commits
allocated. A checkpoint is a run from position 0 with no retractions, whose
term section holds every canonical id from 1 to its counter.

**Key sections** start at offset 0 and follow each other with no gap. Each is
a sequence of **blocks** of 128 keys (the last may hold fewer), compressed
(ADR 0080):

| Field | |
|---|---|
| `bytes(32)` | the block's first key, four `u64` little-endian |
| per later key: `u8` *d* | the index, 0–3, of the first id that differs from the key before |
| `uleb` | that id's increase over the key before's |
| `uleb` × (3 − *d*) | the ids after it, as they are |

A block uses exactly its bytes and decodes to exactly its keys, or it is
damaged.

**The term section** follows the key sections:

| Region | |
|---|---|
| entries | the entries of counters `From + 1` to `To`, in order, each as storage format §4.4 writes it — the id, then the term |
| offsets | `To − From + 1` `u64`: where each entry starts within the entries, then their end |
| hash index | `To − From` pairs of `u64` hash and `u64` id, ascending by hash, then id |

The **hash** is of the entry's **key** — the entry without its id — with a
language tag's ASCII letters lowercased, since tags compare ignoring case: a
64-bit hash, eight bytes at a time through SplitMix64's finaliser (see
`TermKey.Hash`). It orders the index and is searched by interpolation; it is
not a cryptographic hash, and equal hashes are told apart by comparing keys.

**The term filter** (version 3, ADR 0109) follows the hash index: a blocked
Bloom filter over the same hashes, `max(1, ⌈(To − From) / 64⌉)` blocks of 64
bytes — eight bits a term. A hash's block is `((hash >> 32) × blocks) >> 32`;
its three bits in the block are `hash & 511`, `(hash >> 9) & 511` and
`(hash >> 18) & 511`, each a bit index in the block's 512, least significant
bit first. A lookup by key probes the filter before the index and skips the
run when any of the three bits is clear. A version-2 run has no filter
section, and a reader looks up its index for every key.

**Directory:**

| Size | Field |
|---:|---|
| 4 | keys per block, `128` |
| 4 | key section count, `12`; `13` for a version-5 extent (§7.5) |
| 24 × the count | per key section: `u64` byte offset, `u64` key count, `u64` byte length |
| 32 × Σ blocks | fences: the first key of every block, section by section |
| 8 × Σ blocks | where every block begins within its section, section by section |
| 8 | term section's `From`: the canonical counter before its first entry |
| 8 | term section's `To` |
| 8 | entries' offset |
| 8 | entries' length |
| 8 | offsets' offset: the entries' end |
| 8 | hash index's offset: the offsets' end; in version 2 the index ends at the directory |
| 8 | the blank counter at the run's *to position* |
| 8 | version 3: the filter's offset, the index's end |
| 8 | version 3: the filter's length; the filter ends at the directory |
| 8 × Σ blocks | version 6, before the term words: **key-block checks**, one a block, section by section |
| 8 × pages | version 6, after the term words: **page checks**, one for each 4096 bytes of the term section — its entries, offsets, hash index and filter, from the entries' offset to the filter's end; the last page may be shorter |

A reader holds the fences and block starts in memory — 40 bytes per 128 keys —
and the filter — eight bits a term — and reads a block at a time through the
synchronous blob read; a term by id is two offsets and an entry, a term by key
a filter probe and, when it may be there, a window of the index and the
entries its hash names. In version 6 a key block is verified against its
check when it is read, and a page of the term section the first time any read
touches it. Below version 6, keys and entries are verified only by their
directory's placement; only a set's shared dictionary is still read that way
(§7.5).

Names: a run is `index/runs/<from>-<to>.<n>`, positions in twenty digits and
`n` a sequence number never reused; a checkpoint is `checkpoints/<P>`.

### 7.3 Projection state — `derived/index/state`

Kind 3; *to position* is the projection's position, which is the last run's.
Its contents are its directory, at offset 0:

| Size | Field |
|---|---|
| 8 | the next run sequence number |
| 4 | run count |
| per run | `u16` name length, UTF-8 blob name, `u64` from position, `u64` to position |

Runs are listed oldest first; their ranges are contiguous from 0 to *to
position*. The oldest may be a checkpoint, named as one. The file is replaced
atomically, which is how the projection's position is persisted with its state
(ADR 0016). Runs that no valid state names are deleted on open.

### 7.3a Graph-version index — `derived/index/graphs`, `derived/checkpoints/<P>.graphs`

Kind 5 (ADR 0125, specification 1.7). *To position* is the position the index
is at, and *to hash* that commit's header hash; *from position* is 0. Its
contents are its directory, at offset 0, little-endian:

| Size | Field |
|---|---|
| 8 | the last position that touched every graph (a `Settings` or `Erasure` commit), 0 if none |
| 8 | entry count |
| 16 per entry | `u64` graph id, `u64` the position of the last commit that touched it |

Entries are sorted by graph id. A lookup reads the directory whole and
verifies its SHA-256 against the header before it searches it (ADR 0213);
the index is small, a few megabytes at the most graphs a dataset holds. `index/graphs` is written at the head by maintenance;
`checkpoints/<P>.graphs` after the checkpoint at `P`, and deleted before it
when the checkpoint is dropped, so a crash leaves a checkpoint without its
index, never the reverse; opening deletes any `<P>.graphs` whose checkpoint
is not one of this log's. Both
are a cache: one that does not verify, or names another commit than the log
holds at its position, is a miss, and the index is rebuilt from the log after
the newest one that verifies.

### 7.4 Commit index — `derived/index/commits/<from>-<to>.<n>`

Kind 4 (ADR 0089). The entries of the commits after *from position* up to *to
position*, end to end from offset 0, 80 bytes each, little-endian:

| Offset | Size | Field |
|---:|---:|---|
| 0 | 8 | the commit's timestamp, in ticks |
| 8 | 32 | the hash of its header |
| 40 | 4 | the segment its first record is in |
| 44 | 4 | zero |
| 48 | 8 | the offset of its first record in that segment |
| 56 | 8 | the canonical counter after it |
| 64 | 8 | the blank counter after it |
| 72 | 8 | the bytes of the log's records up to its end |

The directory follows the entries, at *directory offset* = 80 × the count:

| Size | Field |
|---|---|
| 4 | entries per block, `128` |
| 8 | the count, *to position* − *from position* |
| 8 per block | the first timestamp of each block |
| 8 per block | version 6: the check of each block's entries (§7.5's check function) |

The header's hash at *to position* is the last entry's header hash. A blob is
used only as §7.1 says and if its last entry's hash is the header's; on open,
the blobs that continue the chain from position 0 are compared entry by entry
with the log, and the index is rebuilt from the log from the first that
differs. A version-6 blob is verified whole, every block against its check,
when it is loaded. The newest entries are not in a blob but in memory; the blobs are
merged, so there are few. The *n* is a sequence number.

### 7.5 Extents — `derived/extents/<from>-<to>.<n>/`

Version 5 (ADR 0177), and version 4 read (ADR 0138, ADR 0139). A checkpoint is the chain of **extent sets**
the catalog (§7.6) names; a set for the window *(from, to]* is eight files
under one directory name, positions in twenty digits and *n* the catalog's
sequence, never reused:

| File | Kind | |
|---|---|---|
| `order0` … `order5` | 6 | the extent of order *k* |
| `terms` | 7 | the window's dictionary: a run (§7.2) whose twelve key sections are empty, and whose term section holds the canonical ids allocated in the window; version 6, or 4, unchecked, while a reader record says `maxDerived` below 6 (§8.1) |
| `graphs` | 5 | the graph-version index at *to* (§7.3a) |
| `commits` | 4 | optional: the commit index of the window, the entries after *from* up to *to* (§7.4); absent from a set written before milestone Extent maintenance (ADR 0161); in the same version as `terms` |

An **extent** of order *k* is laid out as a run (§7.2): the key sections —
only order *k*'s two of the twelve are not empty, and in version 5 a
thirteenth, the rows within's keys — the term section, empty, and the filter;
then three sections of its own; then the directory, which is a run's with the
key section count `13` and the checks below in version 5, followed by
sixteen `u64` words in version 4 and seventeen in version 5:

| Word | Field |
|---:|---|
| 0 | the order, *k* |
| 1–4 | the smallest key of any row, `K0`–`K3` |
| 5–8 | the largest key of any row |
| 9, 10 | the open positions' offset and length; the offset is where the filter ends |
| 11, 12 | the closing positions' offset and length |
| 13, 14 | the rows within: offset and length; they end where the directory begins |
| 15 | the count of rows within |
| 16 | version 5: *w*, the bytes of one distance, 1 to 8 — the fewest that hold *to* − *from* |

A quad's **intervals** in the window are its assertions paired with the
retractions after them. An interval is **open** if the quad was not asserted at
*from* and is asserted at *to*, its retraction outside the window; it is
**closing** if the quad was asserted at *from* and is not at *to*, its
assertion outside. Every other interval — inside the window, or of a quad
asserted at both *from* and *to* — is a **row within**. A quad asserted
throughout has none.

- The open intervals' keys are the order's **asserted** section, the closing
  intervals' its **retracted** section: the set is the window's exact delta.
  A read of the present reads these two sections and nothing else.
- A **distance** is a position minus *from*; `0` stands for the window's
  boundary.

**Version 5** (ADR 0177) puts every distance in a column beside its keys:

- **Open positions:** one distance per key of the asserted section, its
  assertion, each *w* bytes little-endian, in key order: the *i*th key's at
  *i* × *w*.
- **Closing positions:** the same, per key of the retracted section, its
  retraction.
- **Rows within:** their keys are the thirteenth key section, one key a row,
  in blocks with their fences and block starts in the directory like every
  section's; equal keys follow each other. Their column holds two distances
  a row, the assertion's then the retraction's, each *w* bytes: the *i*th
  row's at 2*i* × *w*. Rows are sorted by key, then assertion, then
  retraction.

- **Checks:** the directory, after the block starts, carries 8 × Σ blocks
  bytes of **key-block checks** — one `u64` a block, section by section — and
  as many again of **column-block checks**: the check of the column bytes of
  each key block's rows (its up to 128 distances, or 256 for the rows within),
  section by section, so a section's column has as many blocks as its keys.
  A check is computed over a block's bytes as: `h = 0x243F6A8885A308D3 ^
  length`; for each whole eight bytes `w`, little-endian, `h = (h ^ w) ×
  0x9E3779B97F4A7C15`; then the remaining bytes, little-endian and zero-filled,
  as one more `w`; then SplitMix64's finaliser (`h ^= h >> 30; h ×=
  0xBF58476D1CE4E5B9; h ^= h >> 27; h ×= 0x94D049BB133111EB; h ^= h >> 31`),
  all modulo 2⁶⁴. Each step is a bijection of `w`, so damage inside one word
  always changes the check. A block is checked when it is read, by a read of
  the present as by a seek, and one that does not match fails the read.

So a key's intervals are reached from the key: a binary search of a
section's fences, one block, and one read of its column's block. A read at a
position *P* strictly inside the window holds a quad at *from* when one of
its rows begins at the boundary, and at *P* when one of its rows covers *P*
(assertion at or before it, retraction after it or none); where the two
differ, the set at *P* asserts or retracts it.

**Version 4**, read until maintenance rewrites the set as version 5:

- **Positions**: ULEB128 of a distance, one per key of the asserted section
  (its assertion), then one per key of the retracted section (its
  retraction), in key order.
- **A row within**: the key's 32 bytes, then ULEB128 of the assertion's
  distance and of the retraction's. Rows are sorted by key, then assertion,
  then retraction.

Nothing in version 4 is reachable but by reading from a section's start, so
a read inside its window narrows the whole set (ADR 0138).

The `terms` file's *from* and *to* and its counters are the window's; each
extent's *to hash* is the log's at *to*. Every extent of a set is one
version: a set is written whole by one build.

### 7.6 Catalog — `derived/catalog`

Kind 8, version 4. *To position* is the position the chain reaches, and *to
hash* the log's header hash there (the genesis hash for an empty chain). Its
contents are its directory, at offset 0:

| Size | Field |
|---|---|
| 8 | the next set sequence number: also the catalog's **version**, which every replacement of the file advances, so a set whose name carries *n* is named only by versions after *n* (ADR 0160) |
| 4 | set count |
| per set | `u16` name length, UTF-8 set name ending in `/`, `u64` from position, `u64` to position |
| the cursor | present when the chain is not empty |
| 4 | the segment where the log continues after *to position* |
| 8 | the offset in it where the next commit's first record starts |
| 8 | the backend's slot for the byte before that offset; 0 on a directory |
| 4 | pin count |
| per pin | `u64` position, its 80-byte commit index entry (§7.4), `u32` segment and `u64` offset where the log continues after it |
| 4 | settings count |
| per settings commit at or below *to position* | `u64` position, `u8` default access scope from it on |

Sets are listed oldest first; their windows are contiguous from 0 to *to
position*. There is a pin for every set's end, the last at *to position*
with *to hash*. An open whose backend keeps its log in parts starts its scan
at the cursor, and reads the commit index below it from the log only when a
read first needs it; a cursor the log does not bear out is ignored (ADR 0139). The file is replaced whole, after every set it names is written.
On open each set is checked as §7.1 says and against the log's counters at its
ends; the chain ends at the first that fails. A backend with one process
deletes on open the sets no catalog names (ADR 0139); a backend shared by
several deletes them by the rule of reader records (§8, ADR 0160). Below the
cursor, the commit index is read from the sets' `commits` files when every set
has one that ends at its pin, and from the log's headers otherwise (ADR 0161).

On an object store, the object `derived/catalog` holds the file behind a
12-byte wrapper — magic `VRVK`, then the writer's epoch as an `i64` — and an
object whose file part is empty stands for no catalog (ADR 0136, ADR 0139).

### 7.7 Checked envelope — kind 9

Version 6 (ADR 0213): the bytes of a projection kept outside the store, such
as the validation projection's snapshot (ADR 0174), written and read through
`Dataset.WriteCheckedAsync` and `Dataset.TryReadCheckedAsync`. *To position*
is the position the bytes were built at and *to hash* the log's header hash
there; *from position* is 0. The contents are the bytes, at offset 0. The
directory follows them:

| Size | Field |
|---|---|
| 8 | the bytes' length, the directory's offset |
| 8 per block | the check of each 65,536 bytes of them; the last block may be shorter |

An envelope is read whole and every block verified, or not at all: one that
does not verify, of another dataset, or bound to a position whose header hash
the log does not hold, is a miss, and the projection is rebuilt from the log.

### 7.8 A bulk load's spills — `derived/bulk/<load>/`

A bulk load's temporary blobs (ADR 0081, ADR 0108), deleted when it ends,
whatever their layout. The load keeps a check of each 4096 bytes of every
spill in memory as it writes it, never in the blob, and verifies each page
the first time it reads it. A spill that does not verify, or is not the
length it was written at, ends the load before its commit:
`load-spill-damaged` (ADR 0213).

## 8. Coordination state in an object store

Objects beside `log/` and `derived/` under a dataset's prefix that instances
use to coordinate, not derived data: **read forever** from the release that
writes them, each with its own format version (ADR 0160). The writer record,
`writer`, is ADR 0136's. `proof/` under the same prefix is reserved and
ignored (§2.1).

### 8.1 Reader record — `readers/<id>`, format 1

One per instance that reads extents from the store — the writer, a follower,
a command-line read — named by its reader id: 1 to 128 ASCII letters, digits,
`-`, `_` or `.`, not starting with `.` (ADR 0160). UTF-8 JSON, one object:

| Member | Type | |
|---|---|---|
| `format` | number | `1` |
| `reader` | string | the reader id, the object's name |
| `holder` | string, optional | the name the instance gives itself, for the operator |
| `catalogOldest` | number | the oldest catalog version (§7.6) the instance's reads hold |
| `catalogNewest` | number | the newest catalog version they hold |
| `at` | string, optional | when the record was written, ISO 8601 round-trip, by the host's clock; for the operator, never compared |
| `state` | string | `announced`, or `forgotten` for the operator's tombstone, which is deleted after it is written |
| `maxDerived` | number, optional | the newest derived format (§7) the instance reads; absent means `4`, as in a record written before #133. Every writer since writes it (ADR 0178) |

- **Written only by its reader**, by create-if-absent or by replace over what
  a previous run of the same id left, then by replace-if-unchanged when the
  interval changes, and deleted on a clean close. An operator's forget
  replaces it by its tombstone against the version read, then deletes it.
- **A record holds a set** whose name carries *n* and that the catalog of
  version *r* stopped naming when `catalogOldest < r`, `catalogNewest > n` and
  `r > n + 1`: some version it announces names the set. The writer deletes a
  set no present record holds, after the swap that removed it.
- **A record of another `format`, or one that does not parse, holds every
  version.** It is never ignored.
- **While a present record's `maxDerived` is below 5**, the writer rewrites
  no format-4 extent set, and a merge or split of format-4 sets writes format
  4 (ADR 0178); a record of another `format` counts as `4`. Adding the field
  leaves the record format 1.
- **While a present record's `maxDerived` is below 6**, a set's `terms` and
  `commits` are written in version 4, and the writer rewrites no set for its
  version-4 blobs; once none is, maintenance rewrites them in version 6, the
  oldest set first (ADR 0213). This build's records say `6`.


### 8.2 Writer record — `writer`, format 1

One per dataset, beside `log/`: who holds the writer epoch, whether it was
released and why, and every claim's history (ADRs 0136, 0179). UTF-8 JSON, one
object, written by create-if-absent once and then only by
replace-if-unchanged against the version read:

| Member | Type | Meaning |
|---|---|---|
| `format` | number | `1`. Another value is refused, never guessed at |
| `epoch` | number | the current writer epoch, from 1 |
| `holder` | string | the instance that claimed it |
| `released` | string, optional | present when the holder released the epoch: `shutdown`, `operator-takeover`, `placement`, `storage-error`, `local-disk-error`, or `promotion` (a promotion of a copy that did not finish, or that no fleet serves, ADR 0185) |
| `history` | array | every claim, in epoch order |

Each claim in `history`:

| Member | Type | Meaning |
|---|---|---|
| `epoch` | number | the epoch claimed |
| `holder` | string | the instance that claimed it |
| `trigger` | string | why: `restart` (an open for write), `operator` (`varve lease --take`), `abdication` (a claim of a released epoch), `probe` (a takeover request, ADR 0179 point 6), or `promotion` (an operator promoted a copy on another store, ADR 0185) |
| `at` | string | when, an `xsd:dateTime` in UTC, for the operator; nothing decides by it |
| `fence` | string, optional | the log slot the claim fenced, `NNNNNNNN.chunks/CCCCCCCC` |
| `address` | string, optional | where the holder answered, its `Varve:Fleet:InternalUrl`; a forwarder routes writes to it, and the automation asks it before a takeover (ADR 0181) |
| `released` | string, optional | how the epoch ended, as `released` above |

A reader ignores members it does not know, so a later version may add one and
stay format 1. An unknown `trigger` or `released` value is refused with the
record, never read as another. The epoch history is how an operator reads a
handover: a run of `restart` claims alternating between two holders means two
writers are configured for one dataset, where `abdication` after a release,
or `probe`, is a handover (ADR 0179 point 11).

### 8.3 Lineage record — `lineage`, format 1

At most one per dataset, beside `writer`: what a copy of a dataset is (ADR
0185). A dataset that is not a copy has none. UTF-8 JSON, one object. Log
shipping creates it by create-if-absent before the first object of a new
target (ADR 0184), and a promotion replaces it by replace-if-unchanged
against the version read.

| Member | Type | Meaning |
|---|---|---|
| `format` | number | `1` |
| `state` | string | `replica`: log shipping writes this copy, and nothing else does. `promoted`: an operator made it the dataset |
| `source` | object | the dataset it was shipped from |
| `promoted` | object, when `state` is `promoted` | the promotion |
| `earlier` | array, optional | the chain: for a copy of a promoted copy, every earlier source with that copy's promotion, oldest first. Each item is `{"source": …, "promoted": …}` as below. Absent or empty for a copy of a dataset that was never a copy |

`source`:

| Member | Type | Meaning |
|---|---|---|
| `store` | string | the source's store, as it was declared: a container's URL, `s3://bucket` |
| `prefix` | string, optional | the dataset's prefix in it, ending in `/`; absent for the store's root |
| `dataset` | string | the dataset's id, as `log/MANIFEST` has it. A copy has its source's id |
| `fleet` | string, optional | the id of the source fleet's system dataset: the fleet whose positions the copy's commits record (ADR 0165) |

`promoted`:

| Member | Type | Meaning |
|---|---|---|
| `epoch` | number | the epoch the promotion claimed, above every epoch that was shipped |
| `position` | number | the last position the source's fleet wrote: the position at the promotion's fence, which the promoted copy continues from. Until `fence` is written it is the position the promotion first verified |
| `hash` | string | the header hash of the commit at that position, 64 hexadecimal digits |
| `fence` | string, optional | the log slot of the promotion's fence, `NNNNNNNN.chunks/CCCCCCCC`. It is written last, with `position` and `hash` as they are at the fence. **A promotion with no `fence` has not finished** |
| `at` | string | when, an `xsd:dateTime` in UTC to the second, for the operator; nothing decides by it |
| `by` | string | the instance that promoted it |

**Which fleet wrote a position** is read from the record alone. Positions
up to the first item of `earlier`'s promoted position were written by that
item's source fleet, the next range by the next item's, and so on.
Positions after those and up to `promoted.position`, or every other
position of a `replica`, were written by `source`'s fleet. Positions above
`promoted.position` were written by the fleet that serves the copy.

**It is read conservatively** (ADR 0217). A record of another `format`, one
that does not parse, a `promoted` one with no `promoted` member, and one
whose `earlier` is not in rising order of position are not understood: the dataset is treated as a replica, and the record is never
written on. A `state` this version does not know is held as written and is
a replica. A reader ignores members it does not know.

**A replica is never opened for write.** An open for write, a takeover and
a claim in place read the record first and refuse with
`DatasetIsReplicaException` before anything is written, the probe of §8
included. A read-only open reads it as it reads any dataset.
