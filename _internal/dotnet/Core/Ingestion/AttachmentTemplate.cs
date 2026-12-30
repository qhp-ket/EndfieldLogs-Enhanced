namespace EndfieldLogs.Core.Ingestion;

/// <summary>Only these resources have four interchangeable layers on one target and one shared instance.</summary>
public static class AttachmentTemplate
{
    public const int Capacity = 4;
    public const string Guard = "buff_physical_no_guard";

    public static string? Element(string key) => key switch
    {
        Guard => "physical",
        "buff_common_energy_shard_attached_cryst" => "cryst",
        "buff_common_energy_shard_attached_fire" => "fire",
        "buff_common_energy_shard_attached_pulse" => "pulse",
        "buff_common_energy_shard_attached_natural" => "natural",
        _ => null
    };
}
