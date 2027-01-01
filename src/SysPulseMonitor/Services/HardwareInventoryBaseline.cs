using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SysPulseMonitor.Services;

public sealed record HardwareIdentity(string Kind,string Slot,string Model,string Manufacturer,long CapacityBytes,string SerialDigest)
{
    public static string Normalize(string? text)=>(text??"").Trim().ToUpperInvariant();
    public static string DigestSerial(string? serial)
    {
        string s=Normalize(serial);
        if(s.Length<4||s.All(c=>c=='0'||c=='F')||s is "UNKNOWN" or "NONE" or "DEFAULT STRING" or "TO BE FILLED BY O.E.M." or "NOT SPECIFIED")return "";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public string StableKey=>string.Join("|",Normalize(Kind),Normalize(Slot),Normalize(Model),Normalize(Manufacturer),CapacityBytes,SerialDigest);
    [System.Text.Json.Serialization.JsonIgnore]
    public string Display=>string.Join(" · ",new[]{Slot,Manufacturer,Model,CapacityBytes>0?$"{CapacityBytes/(1024d*1024*1024):0.#} GB":""}.Where(x=>!string.IsNullOrWhiteSpace(x))).Trim();
}

public sealed class HardwareInventoryScan
{
    public DateTime ScannedUtc {get;set;}=DateTime.UtcNow;
    public List<HardwareIdentity> Items {get;set;}=new();
    public HashSet<string> CompleteKinds {get;set;}=new(StringComparer.OrdinalIgnoreCase);
}
public sealed class HardwareBaselineDocument
{
    public int Version {get;set;}=1;
    public DateTime SavedUtc {get;set;}
    public List<HardwareIdentity> Items {get;set;}=new();
    public HashSet<string> CompleteKinds {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public string AcknowledgedSignature {get;set;}="";
}
public sealed record HardwareChange(string Kind,string Change,HardwareIdentity? Before,HardwareIdentity? After);
public static class HardwareBaselineComparer
{
    public static bool IsFreshScan(DateTime? scannedUtc,bool failed,DateTime nowUtc)
        => !failed&&scannedUtc is DateTime measured&&measured<=nowUtc.AddMinutes(1)&&nowUtc-measured<=TimeSpan.FromMinutes(30);
    public static string KindLabel(string kind,bool vi)=>kind switch
    {
        "Board"=>vi?"Bo mạch":"Motherboard",
        "Storage"=>vi?"Ổ lưu trữ":"Storage",
        _=>kind
    };
    public static readonly string[] RequiredKinds={"CPU","Board","RAM","GPU","Storage"};
    public static List<HardwareChange> Compare(HardwareBaselineDocument baseline,HardwareInventoryScan scan)
    {
        var result=new List<HardwareChange>();
        foreach(var kind in RequiredKinds)
        {
            // Missing/unreadable categories never imply removal.
            if(!baseline.CompleteKinds.Contains(kind)||!scan.CompleteKinds.Contains(kind))continue;
            var old=baseline.Items.Where(x=>x.Kind==kind).ToList();var current=scan.Items.Where(x=>x.Kind==kind).ToList();
            for(int i=old.Count-1;i>=0;i--)
            {
                int same=current.FindIndex(x=>x.StableKey==old[i].StableKey);
                if(same>=0){old.RemoveAt(i);current.RemoveAt(same);}
            }
            // A unique stable slot is evidence of a possible replacement. Without it, report added/removed rather than invent pairing.
            for(int i=old.Count-1;i>=0;i--)
            {
                var a=old[i];if(string.IsNullOrWhiteSpace(a.Slot))continue;
                if(old.Count(x=>HardwareIdentity.Normalize(x.Slot)==HardwareIdentity.Normalize(a.Slot))!=1)continue;
                var candidates=current.Where(x=>HardwareIdentity.Normalize(x.Slot)==HardwareIdentity.Normalize(a.Slot)).ToList();
                if(candidates.Count!=1)continue;
                var next=candidates[0];
                // Missing serial on one side alone is not a replacement; retain model/capacity evidence.
                bool sameModel=HardwareIdentity.Normalize(a.Model)==HardwareIdentity.Normalize(next.Model)&&HardwareIdentity.Normalize(a.Manufacturer)==HardwareIdentity.Normalize(next.Manufacturer)&&a.CapacityBytes==next.CapacityBytes;
                if(!sameModel||(!string.IsNullOrEmpty(a.SerialDigest)&&!string.IsNullOrEmpty(next.SerialDigest)&&a.SerialDigest!=next.SerialDigest))
                    result.Add(new(kind,"Changed",a,next));
                old.RemoveAt(i);current.Remove(next);
            }
            // For unslotted equal model/capacity with missing serial, same-model replacement is unverifiable.
            for(int i=old.Count-1;i>=0;i--)
            {
                var a=old[i];int same=current.FindIndex(x=>HardwareIdentity.Normalize(x.Model)==HardwareIdentity.Normalize(a.Model)&&
                    HardwareIdentity.Normalize(x.Manufacturer)==HardwareIdentity.Normalize(a.Manufacturer)&&x.CapacityBytes==a.CapacityBytes&&
                    HardwareIdentity.Normalize(x.Slot)==HardwareIdentity.Normalize(a.Slot)&&(x.SerialDigest.Length==0||a.SerialDigest.Length==0));
                if(same>=0){old.RemoveAt(i);current.RemoveAt(same);}
            }
            foreach(var a in old)result.Add(new(kind,"Removed",a,null));
            foreach(var n in current)result.Add(new(kind,"Added",null,n));
        }
        return result;
    }
    public static string Signature(IEnumerable<HardwareChange> changes)
    {
        string s=string.Join("\n",changes.Select(c=>$"{c.Kind}|{c.Change}|{c.Before?.StableKey}|{c.After?.StableKey}").OrderBy(x=>x,StringComparer.Ordinal));
        return s.Length==0?"":Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    }
}

// One-way local comparison. Saving a baseline or acknowledging a change is an explicit UI command.
public sealed class HardwareBaselineMonitor
{
    private readonly string _path;
    private readonly Func<HardwareInventoryScan> _probe;
    private Task<HardwareInventoryScan>? _task;
    private DateTime _nextScanUtc=DateTime.MinValue,_candidateUtc;
    private string _candidate="",_notified="";
    private bool _requested;
    public HardwareBaselineDocument? Baseline {get;private set;}
    public HardwareInventoryScan? Current {get;private set;}
    public List<HardwareChange> ConfirmedChanges {get;private set;}=new();
    public bool Busy=>_task!=null;
    public bool CanSave=>!Busy&&Error==null&&Current is { } scan&&scan.CompleteKinds.Count>0&&DateTime.UtcNow-scan.ScannedUtc<=TimeSpan.FromMinutes(5)&&scan.ScannedUtc<=DateTime.UtcNow.AddMinutes(1);
    public string? Error {get;private set;}
    public event Action? StateChanged;
    public event Action<int>? ChangeDetected;
    public HardwareBaselineMonitor(string path,Func<HardwareInventoryScan> probe)
    {
        _path=path;_probe=probe;
        try
        {
            if(File.Exists(path))
            {
                var doc=JsonSerializer.Deserialize<HardwareBaselineDocument>(File.ReadAllText(path));
                if(doc==null||doc.Version!=1||doc.Items.Count>512||doc.CompleteKinds.Any(x=>!HardwareBaselineComparer.RequiredKinds.Contains(x)))
                    throw new InvalidDataException("Baseline format invalid");
                Baseline=doc;
            }
        }
        catch{Error="load";}
    }
    public void RequestScan(){_requested=true;_nextScanUtc=DateTime.MinValue;}
    public void Tick(DateTime nowUtc)
    {
        if(_task is {IsCompleted:true} done)
        {
            _task=null;_nextScanUtc=nowUtc.AddMinutes(15);
            if(done.Status==TaskStatus.RanToCompletion)
            {
                Current=done.Result;Error=null;
                if(Baseline!=null)
                {
                    var changes=HardwareBaselineComparer.Compare(Baseline,Current);
                    string sig=HardwareBaselineComparer.Signature(changes);
                    if(sig.Length==0){_candidate="";ConfirmedChanges.Clear();}
                    else if(sig==_candidate&&nowUtc-_candidateUtc>=TimeSpan.FromSeconds(10))
                    {
                        ConfirmedChanges=changes;
                        if(sig!=_notified&&sig!=Baseline.AcknowledgedSignature){_notified=sig;ChangeDetected?.Invoke(changes.Count);}
                    }
                    else{_candidate=sig;_candidateUtc=nowUtc;_nextScanUtc=nowUtc.AddSeconds(10);}
                }
            }
            else{Error="scan";_candidate="";}
            StateChanged?.Invoke();
        }
        if(_task==null&&(_requested||Baseline!=null)&&nowUtc>=_nextScanUtc)
        {
            _requested=false;_task=Task.Run(_probe);StateChanged?.Invoke();
        }
    }
    public bool SaveCurrentBaseline()
    {
        if(!CanSave||Current==null)return false;
        var old=Baseline;var groups=new HashSet<string>(old?.CompleteKinds??new(),StringComparer.OrdinalIgnoreCase);
        var items=old?.Items.Where(x=>!Current.CompleteKinds.Contains(x.Kind)).ToList()??new List<HardwareIdentity>();
        groups.UnionWith(Current.CompleteKinds);
        items.AddRange(Current.Items.Where(x=>Current.CompleteKinds.Contains(x.Kind)));
        var next=new HardwareBaselineDocument{SavedUtc=DateTime.UtcNow,CompleteKinds=groups,Items=items};
        if(!Write(next))return false;
        Baseline=next;ConfirmedChanges.Clear();_candidate=_notified="";StateChanged?.Invoke();return true;
    }
    public bool Acknowledge()
    {
        if(Baseline==null||ConfirmedChanges.Count==0)return false;
        var next=new HardwareBaselineDocument{SavedUtc=Baseline.SavedUtc,Items=Baseline.Items,CompleteKinds=Baseline.CompleteKinds,
            AcknowledgedSignature=HardwareBaselineComparer.Signature(ConfirmedChanges)};
        if(!Write(next))return false;
        Baseline=next;StateChanged?.Invoke();return true;
    }
    private bool Write(HardwareBaselineDocument next)
    {
        try{AtomicJsonFile.Write(_path,JsonSerializer.Serialize(next,new JsonSerializerOptions{WriteIndented=true}));Error=null;return true;}
        catch{Error="save";StateChanged?.Invoke();return false;}
    }
}
