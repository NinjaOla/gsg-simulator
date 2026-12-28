using System.Text.Json.Serialization;

namespace SimEngine.Contracts;

/// <summary>
/// A command submitted by a player. The session validates it against the
/// game's <see cref="GameSettings"/> and applies it between ticks. New
/// commands must be listed here to cross the wire.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(PausePlayerCommand), "pause")]
[JsonDerivedType(typeof(ResumePlayerCommand), "resume")]
[JsonDerivedType(typeof(SetSpeedPlayerCommand), "setSpeed")]
[JsonDerivedType(typeof(SelectEntityCommand), "selectEntity")]
[JsonDerivedType(typeof(ChooseEventOptionIntent), "chooseEventOption")]
[JsonDerivedType(typeof(DeployUnitIntent), "deployUnit")]
[JsonDerivedType(typeof(MoveUnitIntent), "moveUnit")]
[JsonDerivedType(typeof(StopUnitIntent), "stopUnit")]
[JsonDerivedType(typeof(SetLinkClosedIntent), "setLinkClosed")]
public abstract record PlayerCommand;

/// <summary>Lobby only. Request exclusive control, or pass null to spectate.</summary>
public sealed record SelectEntityCommand(uint? EntityId) : PlayerCommand;

/// <summary>Game-specific input. Only the server supplies the issuing entity.</summary>
public abstract record EntityIntent : PlayerCommand;

public sealed record DeployUnitIntent(double Longitude, double Latitude, string TypeId = "infantry") : EntityIntent;
public sealed record MoveUnitIntent(uint UnitId, double Longitude, double Latitude, bool Append = false) : EntityIntent;
public sealed record StopUnitIntent(uint UnitId) : EntityIntent;
public sealed record SetLinkClosedIntent(string LinkId, bool Closed) : EntityIntent;

/// <summary>Choose a pending narrative option for the player's assigned country.</summary>
public sealed record ChooseEventOptionIntent(long InstanceId, string OptionId) : EntityIntent;

/// <summary>Pause the simulation (no-op if already paused). Governed by <see cref="GameSettings.PauseControl"/>.</summary>
public sealed record PausePlayerCommand : PlayerCommand;

/// <summary>Resume the simulation (no-op if already running). Governed by <see cref="GameSettings.PauseControl"/>.</summary>
public sealed record ResumePlayerCommand : PlayerCommand;

/// <summary>Change the speed level (1–5). Governed by <see cref="GameSettings.SpeedControl"/>.</summary>
public sealed record SetSpeedPlayerCommand(int Speed) : PlayerCommand;
