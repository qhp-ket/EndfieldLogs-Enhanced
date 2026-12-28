using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Core.Reporting;

/// <summary>Shared ATB totals for recorded battles and Endaxis. Each change belongs to exactly one category.</summary>
public sealed class TeamEnergyTotals
{
    private double spent, recovered, refunded, heavyExecution;

    public void Add(string kind, double amount)
    {
        switch (kind)
        {
            case "spent": spent += amount; break;
            case "recovered": recovered += amount; break;
            case "refunded": refunded += amount; break;
            case "heavy_execution": heavyExecution += amount; break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    public EvidenceObject Export() => BuffEvidence.Object(("spent", new EvidenceReal(spent)),
        ("recovered", new EvidenceReal(recovered)), ("refunded", new EvidenceReal(refunded)),
        ("heavy_execution", new EvidenceReal(heavyExecution)));
}
