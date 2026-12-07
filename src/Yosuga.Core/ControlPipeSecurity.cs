using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Yosuga.Core;

/// <summary>
/// Access rules of the per-user control pipe, keyed to the Windows user SID. PipeOptions.CurrentUserOnly is not
/// used: .NET applies it with the token's default owner, which is BUILTIN\Administrators for an elevated token
/// and differs for other logon types, so the same user in another logon session or an administrator terminal
/// was refused.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ControlPipeSecurity
{
    /// <summary>Security for the server end: only <paramref name="user"/>, local connections only.</summary>
    public static PipeSecurity Create(SecurityIdentifier user)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>Creates a listening instance of the control pipe with <see cref="Create"/>.</summary>
    public static NamedPipeServerStream CreateServer(string name, SecurityIdentifier user) =>
        NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Create(user));

    /// <summary>
    /// Throws SERVER_CONTROL_UNTRUSTED unless the connected pipe is owned by <paramref name="user"/>, so that a
    /// pipe created first by another account under the same name is never trusted.
    /// </summary>
    public static void Verify(NamedPipeClientStream pipe, SecurityIdentifier user)
    {
        if (!user.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
            throw new InvalidOperationException("SERVER_CONTROL_UNTRUSTED");
    }

    /// <summary>Opens a client end of the control pipe; connect it, then call <see cref="Verify"/>.</summary>
    public static NamedPipeClientStream CreateClient(SecurityIdentifier user) =>
        new(".", ControlClient.PipeName(user.Value), PipeDirection.InOut, PipeOptions.Asynchronous);
}
