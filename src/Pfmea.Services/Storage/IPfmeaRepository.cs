using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

public interface IPfmeaRepository
{
    bool Exists(string customer);
    Result<PfmeaMasterList> Load(string customer);
    Result Save(PfmeaMasterList masterList);
    Result<PfmeaMasterList> CreateEmpty(string customer);
}
