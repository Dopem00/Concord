using System.Security.AccessControl;
using System.Security.Principal;

namespace Concord.Tests;

/// <summary>A folder whose new files this user may write and delete, and not read: how a file looks to Concord while another
/// program keeps it closed right after it was written.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class NoReading : IDisposable
{
    private readonly DirectoryInfo dir;
    private readonly FileSystemAccessRule rule;

    private NoReading(DirectoryInfo d)
    {
        dir = d;
        rule = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Deny);
        var s = dir.GetAccessControl();
        s.AddAccessRule(rule);
        dir.SetAccessControl(s);
    }

    public static NoReading In(DirectoryInfo dir) => new(dir);

    public void Dispose()
    {
        dir.Refresh();
        if (!dir.Exists) return;
        var s = dir.GetAccessControl();
        s.RemoveAccessRule(rule);
        dir.SetAccessControl(s);
    }
}
