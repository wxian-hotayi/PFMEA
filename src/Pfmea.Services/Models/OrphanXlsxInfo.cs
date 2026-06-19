namespace Pfmea.Services.Models;

/// <summary>
/// An unlinked model xlsx found in the model folder (an <c>.xlsx</c> with no sibling <c>.json</c>).
/// <see cref="IsImportable"/> is true when the file is a structurally valid PFMEA workbook and can
/// therefore be imported as a model; otherwise it can only be moved to backup.
/// </summary>
public sealed record OrphanXlsxInfo(string Name, string FullPath, bool IsImportable);
