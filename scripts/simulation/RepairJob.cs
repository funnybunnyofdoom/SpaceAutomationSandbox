namespace SpaceAutomationSandbox.Simulation;

public enum RepairJobState
{
    ToPatient,
    Mending,
    ToHome,
    Restocking,
    Waiting,
}

/// <summary>
/// Automated repairs (#153, from the creator's issue): a ship with repair drones flies to your damaged craft, the worst first
/// (through warp gates too), holds beside each while its drones mend it, and goes home to restock materials when its hold runs short.
/// </summary>
public sealed class RepairJob : ShipJob
{
    public RepairJob(CraftId homeId) : base("", homeId) { }

    public RepairJobState State { get; internal set; } = RepairJobState.ToPatient;

    /// <summary>The craft it's going to mend (None until picked). Saved.</summary>
    public CraftId PatientId { get; internal set; } = CraftId.None;

    /// <summary>Name of the patient, for the status line (set by the simulation).</summary>
    internal string PatientName { get; set; } = "";

    public override string Kind => "repair";

    protected override int StateKey => (int)State * 100_000 + (int)(PatientId.Value % 100_000);

    protected override string JobStatus => !Active ? "stopped"
        : State switch
        {
            RepairJobState.Waiting => $"waiting: {WaitReason}",
            RepairJobState.ToPatient => $"flying to mend {PatientName}",
            RepairJobState.Mending => $"mending {PatientName}",
            RepairJobState.ToHome => "flying home for materials",
            _ => "loading repair materials",
        };
}
