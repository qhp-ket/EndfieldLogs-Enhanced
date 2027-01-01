using System.Numerics;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Events;

// A single detail, prior to display rounding. Keep optional protocol evidence
// separate from the typed values used for hit and participant accounting.
internal readonly record struct DamageFact(BigInteger Sequence, double Amount, double CurrentHp, bool Critical,
    string Attacker, string? AttackerId, string Target, string? TargetId, string Skill,
    EvidenceObject Action, EvidenceObject Blackboards, EvidenceObject Evidence);
