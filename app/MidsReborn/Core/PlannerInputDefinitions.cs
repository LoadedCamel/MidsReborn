using MidsReborn.Data;

namespace Mids_Reborn.Core;

// These are catalog definitions. The chosen value lives only on PowerEntry.PlannerInputs.
internal readonly record struct PlannerInputDefinition(
    string Key,
    string Label,
    string Kind,
    int Minimum,
    int Maximum,
    int DefaultValue,
    int Increment,
    string Unit,
    string SharedLimitGroup,
    int SharedLimitMaximum,
    int DurationSeconds);

// A binding names the exact source effect affected by a planner input.
internal readonly record struct PlannerInputBinding(
    string InputKey,
    string Kind,
    string PowerKey,
    string SourceSelector,
    string Variable,
    int GrantCount,
    int Minimum,
    int? MaximumExclusive,
    string GrantedPowerKey,
    float SecondsPerFoe,
    string PriorInputKey,
    int CopyLimit,
    PlannerInputTargetQualification TargetQualification);
