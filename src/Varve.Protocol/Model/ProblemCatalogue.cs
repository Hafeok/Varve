// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Varve.Events;

namespace Varve.Protocol.Model;

/// <summary>
/// One problem type's fixed shape (ADR 0119): its <c>title</c>, its
/// <c>status</c>, and the extension members it may carry. Every problem the
/// protocol writes takes its shape from here, and its page in
/// <c>docs/problems/</c> states the same.
/// </summary>
public sealed class ProblemShape
{
    internal ProblemShape(ProblemType type, int status, string title, params string[] members)
    {
        Type = type;
        Status = status;
        Title = title;
        Members = [.. members];
    }

    /// <summary>The type, an IRI under <see cref="ProblemType.Namespace"/>.</summary>
    public ProblemType Type { get; }

    /// <summary>The HTTP status every problem of this type is answered with, as <c>HttpResponse.StatusCode</c> takes it.</summary>
    [DesignDecision(typeof(HeadersAndTheProblemCatalogue.ProblemShapeBoundaryPrimitives), Scope = ExceptionScope.Boundary)]
    public int Status { get; }

    /// <summary>The short, human-readable summary of the type, the same on every instance.</summary>
    [DesignDecision(typeof(HeadersAndTheProblemCatalogue.ProblemShapeBoundaryPrimitives), Scope = ExceptionScope.Boundary)]
    public string Title { get; }

    /// <summary>The extension members an instance may carry, and no other.</summary>
    public ImmutableArray<string> Members { get; }

    /// <summary>The page's name under <c>docs/problems/</c>: the IRI's last segment.</summary>
    [DesignDecision(typeof(HeadersAndTheProblemCatalogue.ProblemShapeBoundaryPrimitives), Scope = ExceptionScope.Boundary)]
    public string Name => Type.Value[ProblemType.Namespace.Length..];

    /// <summary>Whether an instance may carry <paramref name="member"/>.</summary>
    internal bool Allows(string member) => Members.Contains(member, StringComparer.Ordinal);
}

/// <summary>
/// The catalogue of every problem type the server can emit (ADR 0119), each
/// with its status, title and members fixed. The writer emits only from it;
/// a test enumerates it against <c>docs/problems/</c>.
/// </summary>
public static class ProblemCatalogue
{
    /// <summary>Every type, in status order.</summary>
    public static ImmutableArray<ProblemShape> All { get; } =
    [
        new(ProblemType.SparqlSyntax, 400, "The request does not parse.", "line", "column", "offset"),
        new(ProblemType.RdfSyntax, 400, "The RDF body does not parse."),
        new(ProblemType.BadRequest, 400, "The request is not one the protocol accepts."),
        new(ProblemType.EntailmentUnsupported, 400, "The server does not answer this request under that entailment regime.", "value", "supported"),
        new(ProblemType.EntailmentRefused, 400, "The entailment regime refuses this query.", "reason"),
        new(ProblemType.OperationFailed, 400, "An operation failed; nothing was committed."),
        new(ProblemType.Unauthorized, 401, "The request carries no valid bearer token."),
        new(ProblemType.Forbidden, 403, "The caller does not hold the permission the request needs.", "permission", "scope", "dataset", "agent", "plane"),
        new(ProblemType.AgentRequired, 403, "The commit records its agent, and the caller has none."),
        new(ProblemType.GraphNotWritable, 403, "The request changes a graph outside the caller's writable scope.", "graph"),
        new(ProblemType.DatasetNotFound, 404, "No dataset by that name."),
        new(ProblemType.NotFound, 404, "Nothing is served at that address."),
        new(ProblemType.GraphNotFound, 404, "No graph by that name holds a quad."),
        new(ProblemType.PositionNotReached, 404, "The position is after the head.", "headPosition"),
        new(ProblemType.BeforeFirstCommit, 404, "The time is before the first commit."),
        new(ProblemType.BelowArchiveHorizon, 404, "The position is below the archive horizon.", "horizon"),
        new(ProblemType.MethodNotAllowed, 405, "The endpoint does not serve this method."),
        new(ProblemType.NotAcceptable, 406, "Nothing in Accept is a format this endpoint writes."),
        new(ProblemType.Conflict, 409, "Another commit came first.", "position", "expectedPosition", "headPosition", "graphs", "graphsTruncated"),
        new(ProblemType.DatasetOpen, 409, "The dataset is open; close it first."),
        new(ProblemType.EventCatalogueMoved, 409, "The dataset's event declarations are on the management plane.", "manage"),
        new(ProblemType.EventMoveCancelled, 409, "The move of the event declarations was cancelled while it ran.", "position"),
        new(ProblemType.IdempotencyKeyInFlight, 409, "A request with this idempotency key is still being answered."),
        new(ProblemType.PreconditionFailed, 412, "The precondition does not name the current version.", "position", "expectedPosition", "headPosition", "graphs"),
        new(ProblemType.RequestTooLarge, 413, "The request body is over the server's limit.", "limit"),
        new(ProblemType.UnsupportedMediaType, 415, "The request body is in a media type or charset this endpoint does not read."),
        new(ProblemType.Rejected, 422, "A validator rejected the commit.", "report"),
        new(ProblemType.IdempotencyKeyReused, 422, "The idempotency key was sent with another request.", "position"),
        new(ProblemType.IdempotencyKeyExpired, 422, "Whether a write with this idempotency key committed cannot be determined.", "keyPosition", "headPosition", "window"),
        new(ProblemType.EventDeclarationInvalid, 422, "The event declaration is not well formed.", "declaration", "reason"),
        new(ProblemType.EventSchemaIncompatible, 422, "The declaration change is incompatible with its version.", "declaration", "fields"),
        new(ProblemType.EventNotRendered, 422, EventRenderer.ProblemTitle, "event", "eventType", "reason"),
        new(ProblemType.ShapesViolated, 422, "The commit introduces a violation of a shapes binding.", "binding", "shapesGraph", "findings", "report", "shapesChanged"),
        new(ProblemType.BindingNotIncremental, 422, "The binding's shapes cannot be validated incrementally.", "binding", "shapes"),
        new(ProblemType.ShapesInvalid, 422, "The binding's shapes graph is refused.", "binding", "problems"),
        new(ProblemType.MemoryLimitExceeded, 422, "The request needs more memory than the server allows one request.", "limit", "actual"),
        new(ProblemType.AsOfDistanceExceeded, 422, "The as-of position is too far from its nearest checkpoint.", "limit", "actual"),
        new(ProblemType.TooManyLiveTails, 429, "The client holds too many live tails open.", "limit"),
        new(ProblemType.TooManyRequests, 429, "The client sent more requests than the endpoint allows in its window."),
        new(ProblemType.Unavailable, 503, "The dataset cannot answer now.", "reason", "failure"),
        new(ProblemType.CommitOutcomeUnknown, 503, "The write may or may not have been committed.", "position", "requestId"),
        new(ProblemType.StorageFull, 507, "The dataset's storage has no space for the write; nothing was committed."),
        new(ProblemType.ReadLimitExceeded, 503, "The read was cut by a server limit."),
        new(ProblemType.ShuttingDown, 503, "The server is shutting down."),
        new(ProblemType.NotReady, 503, "The server is not ready.", "management", "datasets", "retention", "writesRefused"),
        new(ProblemType.ServerBusy, 503, "The server has as many reads in flight as it allows.", "limit"),
        new(ProblemType.WriterSuperseded, 503, "A newer writer holds the dataset; this instance serves reads only.", "holder", "epoch"),
        new(ProblemType.ManagementBehind, 503, "The server has not applied the management position asked for.", "position", "appliedPosition"),
        new(ProblemType.DatasetBehind, 503, "This instance has not applied the dataset position asked for.", "position", "appliedPosition"),
        new(ProblemType.ValidationBehind, 503, "The validation report has not reached the position asked for.", "binding", "position", "projectedPosition"),
        new(ProblemType.ClassificationBehind, 503, "The classification has not reached the position asked for.", "binding", "position", "projectedPosition"),
        new(ProblemType.InferenceBehind, 503, "The closure has not reached the position asked for.", "binding", "position", "projectedPosition"),
        new(ProblemType.EntailmentNotAvailable, 403, "The materialised closure is not available to this caller."),
        new(ProblemType.InferenceUnavailable, 503, "The binding's materialised closure is not available.", "binding", "reason", "failure", "limit", "reached"),
        new(ProblemType.RowNotWritable, 403, "The request writes a row outside the writable subject set."),
        new(ProblemType.WriterMoved, 503, "The instance a write was forwarded to no longer writes the dataset.", "epoch", "requestId", "reason"),
        new(ProblemType.WriterSteppedDown, 503, "The writer released the dataset and commits nothing more.", "reason"),
        new(ProblemType.TakeoverRefused, 409, "This instance refuses to take the dataset over.", "reason", "epoch"),
        new(ProblemType.DatasetIsReplica, 409, "The dataset is a replica and takes no write.", "reason"),
        new(ProblemType.DeclarationInvalid, 422, "The management declarations are not valid.", "findings"),
        new(ProblemType.ReaderForgotten, 503, "This instance's reader record was forgotten; it attaches again."),
        new(ProblemType.ReadUnannouncedExtentGone, 503, "An unannounced read found an extent gone."),
        new(ProblemType.LoadSpillDamaged, 503, "A bulk load's spill was damaged; nothing was committed."),
    ];

    private static readonly FrozenDictionary<string, ProblemShape> ByType = Index();

    /// <summary>The shape of <paramref name="type"/>.</summary>
    /// <exception cref="KeyNotFoundException">The type is not catalogued, which is a defect: every type the protocol writes is.</exception>
    public static ProblemShape Of(ProblemType type) => ByType[type.Value];

    /// <summary>
    /// Whether <paramref name="type"/> is one a dataset validator raises, so
    /// that a rejection naming it is answered as that type (ADR 0119 amended,
    /// ADR 0145, ADR 0169).
    /// </summary>
    public static bool IsValidatorType(ProblemType type) =>
        type == ProblemType.EventDeclarationInvalid || type == ProblemType.EventSchemaIncompatible
        || type == ProblemType.DeclarationInvalid || type == ProblemType.ManagementBehind || type == ProblemType.EventCatalogueMoved
        || type == ProblemType.ShapesViolated || type == ProblemType.BindingNotIncremental || type == ProblemType.ShapesInvalid
        || type == ProblemType.GraphNotWritable || type == ProblemType.RowNotWritable;

    /// <summary>The shape of <paramref name="type"/>, when it is catalogued.</summary>
    public static bool TryGet(ProblemType type, out ProblemShape? shape) => ByType.TryGetValue(type.Value, out shape);

    /// <summary>
    /// Writes a problem of <paramref name="type"/> as a JSON object: the type,
    /// the catalogue's title and status, <paramref name="detail"/> when given,
    /// and <paramref name="instance"/>, the request id, when given. For a host
    /// writing a problem of its own (a route nobody serves, a drain, a refused
    /// caller) outside the protocol's endpoints.
    /// </summary>
    [DesignDecision(typeof(HeadersAndTheProblemCatalogue.ProblemShapeBoundaryPrimitives), Scope = ExceptionScope.Boundary)]
    public static void Write(Utf8JsonWriter json, ProblemType type, string? instance, string? detail, Action<Utf8JsonWriter>? members = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        ProblemShape shape = Of(type);
        json.WriteStartObject();
        json.WriteString("type", type.Value);
        json.WriteString("title", shape.Title);
        json.WriteNumber("status", shape.Status);

        if (detail is not null)
        {
            json.WriteString("detail", detail);
        }

        if (instance is not null)
        {
            json.WriteString("instance", instance);
        }

        members?.Invoke(json);
        json.WriteEndObject();
    }

    private static FrozenDictionary<string, ProblemShape> Index()
    {
        Dictionary<string, ProblemShape> index = new(StringComparer.Ordinal);

        foreach (ProblemShape shape in All)
        {
            index.Add(shape.Type.Value, shape);
        }

        return index.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
