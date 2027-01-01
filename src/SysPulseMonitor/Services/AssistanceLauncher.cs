using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace SysPulseMonitor.Services;

internal enum AssistanceDestination { LanInvitation, QuickAssist, RemoteSettings, QuickAssistHelp }
internal enum AssistanceLaunchState { Requested, Missing, Blocked, Cancelled, Failed, Invalid }
internal enum AssistanceReceivePolicy { Allowed, Disabled, OrganizationBlocked, Unknown }
internal sealed record AssistanceLaunchResult(AssistanceLaunchState State,int? Code=null);
internal sealed record AssistanceReadiness(bool MsraPresent,AssistanceReceivePolicy Receiving,bool? QuickProtocol);

/// <summary>User-click-only Windows tools. Never enable remote access, send invitations,
/// authenticate, connect to a peer, open received files or change the firewall.</summary>
internal static class AssistanceLauncher
{
    internal static AssistanceReceivePolicy EvaluateReceiving(int? policy,int? local)
        => policy==0?AssistanceReceivePolicy.OrganizationBlocked:
           policy==1?AssistanceReceivePolicy.Allowed:
           local==0?AssistanceReceivePolicy.Disabled:
           local==1?AssistanceReceivePolicy.Allowed:AssistanceReceivePolicy.Unknown;

    internal static AssistanceReadiness Probe()
    {
        if(!OperatingSystem.IsWindows())return new(false,AssistanceReceivePolicy.Unknown,null);
        int? policy=null,local=null;bool? protocol=null;
        try
        {
            using var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services");
            policy=key?.GetValue("fAllowToGetHelp") as int?;
        }catch{}
        try
        {
            using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Remote Assistance");
            local=key?.GetValue("fAllowToGetHelp") as int?;
        }catch{}
        try{using var key=Registry.ClassesRoot.OpenSubKey("ms-quick-assist");protocol=key!=null;}catch{}
        return new(File.Exists(Path.Combine(Environment.SystemDirectory,"msra.exe")),EvaluateReceiving(policy,local),protocol);
    }

    internal static AssistanceLaunchResult FromException(Exception ex)
    {
        if(ex is OperationCanceledException)return new(AssistanceLaunchState.Cancelled);
        if(ex is UnauthorizedAccessException)return new(AssistanceLaunchState.Blocked);
        if(ex is Win32Exception win)return new(win.NativeErrorCode switch
        { 2 or 3 or 1155=>AssistanceLaunchState.Missing,5 or 740 or 1260=>AssistanceLaunchState.Blocked,
          1223=>AssistanceLaunchState.Cancelled,_=>AssistanceLaunchState.Failed },win.NativeErrorCode);
        return new(AssistanceLaunchState.Failed);
    }

    internal static AssistanceLaunchResult InterpretProcess(bool shellActivation,bool processReturned,int? exitCode)
    {
        if(!processReturned&&!shellActivation)return new(AssistanceLaunchState.Failed);
        if(exitCode.HasValue&&exitCode.Value!=0)return new(AssistanceLaunchState.Failed,exitCode);
        // Shell activation may return no process on success; a zero exit may be a broker.
        // Never treat either as a verified window or connected session.
        return new(AssistanceLaunchState.Requested);
    }

    internal static async Task<AssistanceLaunchResult> OpenAsync(AssistanceDestination destination,bool vi)
    {
        if(!OperatingSystem.IsWindows())return new(AssistanceLaunchState.Missing);
        string? target=destination switch
        {
            AssistanceDestination.LanInvitation=>Path.Combine(Environment.SystemDirectory,"msra.exe"),
            AssistanceDestination.RemoteSettings=>Path.Combine(Environment.SystemDirectory,"SystemPropertiesRemote.exe"),
            AssistanceDestination.QuickAssist=>"ms-quick-assist://",
            AssistanceDestination.QuickAssistHelp=>vi?
                "https://support.microsoft.com/vi-vn/windows/apps/troubleshoot-problems-installing-and-running-quick-assist":
                "https://support.microsoft.com/en-us/windows/apps/troubleshoot-problems-installing-and-running-quick-assist",
            _=>null
        };
        if(target==null)return new(AssistanceLaunchState.Invalid);
        bool shell=destination is AssistanceDestination.QuickAssist or AssistanceDestination.QuickAssistHelp;
        if(!shell&&!File.Exists(target))return new(AssistanceLaunchState.Missing);
        try
        {
            using var process=Process.Start(new ProcessStartInfo(target){UseShellExecute=shell});
            if(process==null)return InterpretProcess(shell,false,null);
            await Task.Delay(650);
            int? exitCode=null;
            try{if(process.HasExited)exitCode=process.ExitCode;}catch(InvalidOperationException){}
            return InterpretProcess(shell,true,exitCode);
        }
        catch(Exception ex){return FromException(ex);}
    }
}
