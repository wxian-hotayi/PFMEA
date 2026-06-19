using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

/// <summary>
/// Persists curated models under {customer}/Models/PFMEA. Each model is a PfmeaMasterList stored as
/// {name}.json with its own timestamped backups. JSON is the source of truth; the xlsx is generated
/// separately (see <see cref="Pfmea.Services.Models.IModelService"/>).
/// </summary>
public interface IModelRepository
{
    IReadOnlyList<ModelSummary> List(string customer);
    bool Exists(string customer, string modelName);
    Result<PfmeaMasterList> Load(string customer, string modelName);
    Result Save(string customer, string modelName, PfmeaMasterList model);
    Result Delete(string customer, string modelName);

    /// <summary>
    /// Full paths of <c>*.xlsx</c> in the model folder that have no sibling <c>*.json</c> (unlinked
    /// models). Excludes Excel <c>~$</c> temp files and never descends into the backup subfolder.
    /// </summary>
    IReadOnlyList<string> ListUnlinkedXlsx(string customer);
}
