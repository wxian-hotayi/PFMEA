using System;
using System.Collections.Generic;

namespace Pfmea.App.ViewModels;

/// <summary>What a host (Masterlist or a single model) supplies to the Revision History window:
/// the title, whether Restore is allowed, header colours for rendering snapshots, and the callbacks
/// that open the View / Compare windows or perform a restore.</summary>
public sealed class RevisionHistoryContext
{
    public required string Title { get; init; }
    public IReadOnlyDictionary<string, List<string?>>? HeaderColors { get; init; }

    /// <summary>Opens the side-by-side compare for revisions a (left) and b (right).</summary>
    public required Action<int, int> Compare { get; init; }

    /// <summary>Opens a single revision read-only.</summary>
    public required Action<int> View { get; init; }

    /// <summary>Performs a restore of the given revision. Returns true when a restore actually
    /// happened (so the history window should close). Null when Restore is not allowed (e.g. models).</summary>
    public Func<int, bool>? Restore { get; init; }

    /// <summary>Whether Restore is offered — true exactly when a <see cref="Restore"/> callback was supplied.</summary>
    public bool CanRestore => Restore != null;
}
