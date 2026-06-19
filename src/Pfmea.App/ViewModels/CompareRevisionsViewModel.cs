using System.Collections.Generic;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

/// <summary>Backs the side-by-side compare window: a heading plus a left and right read-only model
/// view (each a full <see cref="ModelViewViewModel"/> built from a revision snapshot).</summary>
public sealed class CompareRevisionsViewModel
{
    public string Heading { get; }
    public ModelViewViewModel Left { get; }
    public ModelViewViewModel Right { get; }

    public CompareRevisionsViewModel(
        string leftLabel, PfmeaMasterList left,
        string rightLabel, PfmeaMasterList right,
        IReadOnlyDictionary<string, List<string?>>? headerColors)
    {
        Heading = $"{leftLabel}   vs   {rightLabel}";
        Left = new ModelViewViewModel(leftLabel, left, headerColors);
        Right = new ModelViewViewModel(rightLabel, right, headerColors);
    }
}
