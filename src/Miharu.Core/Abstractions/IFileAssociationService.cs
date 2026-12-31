namespace Miharu.Core.Abstractions;

/// <summary>
/// Snapshot of Miharu's per-user OS file association registration status.
/// </summary>
public sealed record FileAssociationStatus(
    bool IsSupportedOnPlatform,
    bool IsRegistered,
    string? RegisteredExecutablePath,
    string Summary);

/// <summary>
/// Outcome of registering file associations or opening OS default-apps settings.
/// </summary>
public sealed record FileAssociationResult(
    bool Succeeded,
    string Message,
    FileAssociationStatus Status);

/// <summary>
/// Registers per-user file associations (<c>HKCU</c>, no admin required) and launches Windows Default Apps settings.
/// </summary>
public interface IFileAssociationService
{
    bool IsSupported { get; }

    FileAssociationStatus GetStatus();

    FileAssociationResult RegisterCurrentUserAssociations(string executablePath);

    FileAssociationResult UnregisterCurrentUserAssociations();

    FileAssociationResult OpenDefaultAppsSettings();
}
