using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Effects;

/// <summary>One source of effect definitions for preflight, windows, allocation and report labels.</summary>
internal sealed class EffectAnalysisCatalog
{
    private readonly ResourceFiles files;
    internal BuffRootCatalog Official { get; }
    internal IReadOnlyDictionary<string, EvidenceObject> Roots { get; }
    internal SkillResourceCatalog Skills { get; }
    internal PacketBuffCatalog Packets { get; }
    internal EffectApproval Approval { get; }
    internal SemanticEffectCatalog Semantics { get; }
    internal EffectStructureCatalog Structure { get; }
    internal EffectSpecificationCatalog Specifications { get; }

    internal EffectAnalysisCatalog(ResourceFiles files)
    {
        this.files = files;
        Official = new(files);
        Skills = new(files);
        Roots = MiminoEffects.ForAnalysis(files, Official.Roots);
        if (Roots.Count > 0 && !Roots.ContainsKey(MorningStar.Key))
            Roots = new BuffRoots(Roots, MorningStar.Key, MorningStar.Projection);
        Packets = PacketBuffCatalog.Load(files, Skills);
        Approval = new(EffectApprovalCatalog.Load(files), Roots, Skills.Buffs, Skills.Skills);
        Semantics = new(Roots, DamageZoneCatalog.Load(files), Approval);
        Structure = new(Roots);
        Specifications = new(Approval, Semantics, Structure);
    }

    internal DynamicEffectSpecificationCatalog Dynamics() => new(Approval, Specifications, Roots, Packets);
    internal PacketEffectDisplayCatalog Display() => new(Packets, EnhancedChildEffectCatalog.Load(files));
    internal BuffLabelCatalog Labels(PacketEffectDisplayCatalog display) =>
        new(Semantics, BuffDisplayClassification.Load(files, Packets), display);
}
