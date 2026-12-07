namespace DotBlaze.Panel.Contracts;

/// <summary>A user with an avatar image for the panel's user menu (Filament's HasAvatar). Return null for initials.</summary>
public interface IHasAvatar
{
    string? GetAvatarUrl();
}

/// <summary>A user whose display name in the panel is not its Name property (Filament's HasName).</summary>
public interface IHasName
{
    string GetPanelName();
}
