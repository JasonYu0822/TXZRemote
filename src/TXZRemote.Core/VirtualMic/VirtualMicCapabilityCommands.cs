namespace TXZRemote.Core.VirtualMic;

public sealed record VirtualMicCapabilityCommands(
    string[] Sdk,
    string[] Release,
    string[] ShellPackage,
    string[] AudioPolicy,
    string[] TargetPackage,
    string[] Id,
    string[] SubmixLib32,
    string[] SubmixLib64,
    string[] PermissionCheck);
