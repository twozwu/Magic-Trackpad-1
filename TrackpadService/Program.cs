using System.Security.Principal;
using System.ServiceProcess;

namespace TrackpadService;

/// <summary>
/// Makes the trackpad work on the secure desktop (administrator prompt, sign-in). The service lives in session 0, which has no
/// screen, so it keeps a helper in the session at the console. Neither accepts input from other programs or reads files that
/// users can change: the only input is the trackpad itself.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        using var me = WindowsIdentity.GetCurrent();
        if (!me.IsSystem) return 2;   // of no use to anyone else
        if (args is ["--helper", var service] && int.TryParse(service, out int id)) return Helper.Run(id);
        if (args.Length > 0) return 2;
        ServiceBase.Run(new Service());
        return 0;
    }
}
