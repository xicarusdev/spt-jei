#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

internal sealed class StashTicket
{
    internal const string Route = "/xicarus/jei/receipt";
    internal const string Settle = "/xicarus/jei/settle";
    internal const string NoRoom = "No room in stash";
    internal const string Unsupported = "The server part of JEI is missing or older";
    internal const string Uncertain = "Connection changed · delivery unconfirmed";
    internal const string Waiting = "Confirming delivery…";
    internal const string Pending = "Confirming the previous item…";
    internal readonly string Token;
    internal readonly string Template;
    readonly string copyId;
    readonly Destination where;
    readonly bool apart;
    internal readonly string Body, ReceiptQuery;
    internal string Epoch {get; private set;}
    internal bool GivingDisabled {get; private set;}
    internal string SettleQuery => Epoch==null ? throw new InvalidOperationException() :
        JsonSerializer.Serialize(new {requestId=Token,epoch=Epoch});

    internal readonly record struct Destination(int? X,int? Y,bool Rotate,string Merge,
        string Parent=null,string Slot=null,int? MergeCount=null)
    {
        internal bool Exact => Parent!=null;
        internal bool Valid => X.HasValue==Y.HasValue && !(X<0 || Y<0) && (!Rotate || X.HasValue) &&
            (Parent==null)==(Slot==null) &&
            (!Exact || Id(Parent) && Slot is {Length:>0 and <=128} && !Slot.Any(char.IsControl)) &&
            (Merge==null ? MergeCount==null : Id(Merge) &&
                (Exact ? X.HasValue && MergeCount is >0 : X==null && MergeCount==null));
        internal bool At(Row row) => row.Parent==Parent && row.Slot==Slot && row.X==X && row.Y==Y && row.Rotate==Rotate;
    }
    internal readonly record struct Row(string Id,string Tpl,int Count,
        string Parent=null,string Slot=null,int? X=null,int? Y=null,bool Rotate=false);
    internal readonly record struct Part(string Id,string Tpl,int Count);
    internal readonly record struct Receipt(string State,string Reason,Row[] Rows, bool Giving=true, bool Containers=false, Part[] Parts=null);
    internal static bool Id(string s) => s is {Length:24} && s!="000000000000000000000000" && s.All(Uri.IsHexDigit);

    internal StashTicket(Wish request,string copy,Destination place,bool apart=false)
    {
        if (request==null || !Id(request.Id) || request.Count<0 ||
            (request.BuildId==null ? request.BuildKey!=null || request.OwnBuild :
                !Id(request.BuildId) || request.BuildKey is not {Length:64} || !request.BuildKey.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f') ||
                copy!=null || place.Merge!=null) ||
            request.Round is {Length:>0} && !Id(request.Round) ||
            (copy==null)!=(request.Copy==null) ||
            copy!=null && (!Id(copy) || request.Round!=null || request.Count!=0 ||
                string.Equals(copy,place.Merge,StringComparison.OrdinalIgnoreCase)) ||
            !place.Valid || apart && place!=default && !place.Exact)
            throw new ArgumentException("Invalid inventory selection");
        Token=Guid.NewGuid().ToString("N");
        Template=request.Id;
        copyId=copy; where=place; this.apart=apart;
        Body=JsonSerializer.Serialize(new
        {
            Action="XicarusJeiGive",requestId=Token,cheats=true,tpl=Template,copyId=copy,
            round=request.Round,count=request.Count,many=request.Many,
            build=request.BuildId,buildKey=request.BuildKey,own=request.OwnBuild,
            parentId=place.Parent,slotId=place.Slot,mergeCount=place.MergeCount,
            x=place.X,y=place.Y,rotate=place.Rotate,mergeId=place.Merge,apart
        });
        ReceiptQuery=JsonSerializer.Serialize(new { requestId=Token });
    }

    static int? NullableInt(JsonElement r,string name)=>r.GetProperty(name).ValueKind==JsonValueKind.Null?
        null:r.GetProperty(name).GetInt32();

    static bool Read(string json,string token,string template,out Receipt reply,out string epoch)
    {
        reply=default;epoch=null;
        if (string.IsNullOrEmpty(json) || json.Length>1048576) return false;
        try
        {
            using var d=JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth=10, AllowDuplicateProperties=false });
            var root=d.RootElement;
            if (root.GetProperty("v").GetInt32()!=1 || root.GetProperty("requestId").GetString()!=token) return false;
            if (root.TryGetProperty("epoch",out var stamp))
            {
                epoch=stamp.GetString();
                if (epoch is not {Length:32} || !Guid.TryParseExact(epoch,"N",out var id0) || id0==Guid.Empty ||
                    root.GetProperty("placement").GetInt32()!=2 || root.GetProperty("settle").GetInt32()!=1 ||
                    root.GetProperty("builds").GetInt32()!=1) return false;
            }
            string state=root.GetProperty("state").GetString();
            var data=root.GetProperty("rows");
            int n=data.GetArrayLength();
            var reason=root.GetProperty("reason").GetString();
            if (reason==null || reason.Length>240 || n>8192 ||
                state is not ("refused" or "ok" or "unknown") ||
                (state=="ok")!=(n>0) || state!="refused" && reason.Length!=0) return false;
            var rows=new Row[n];
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int i=0;
            foreach(var r in data.EnumerateArray())
            {
                var id=r.GetProperty("id").GetString();
                var tpl=r.GetProperty("tpl").GetString();
                int count=r.GetProperty("count").GetInt32();
                if (!Id(id) || !seen.Add(id) || tpl!=template || !Id(tpl) || count<1) return false;
                if (epoch==null && !r.TryGetProperty("parentId",out _)){rows[i++]=new(id,tpl,count);continue;}
                var loc=new Destination(NullableInt(r,"x"),NullableInt(r,"y"),r.GetProperty("rotate").GetBoolean(),
                    null,r.GetProperty("parentId").GetString(),r.GetProperty("slotId").GetString());
                if(!loc.Valid || !loc.Exact || string.Equals(loc.Parent,id,StringComparison.OrdinalIgnoreCase))return false;
                rows[i++]=new(id,tpl,count,loc.Parent,loc.Slot,loc.X,loc.Y,loc.Rotate);
            }
            if (reason.IndexOfAny(new[]{'<','>','\r','\n','\0'})>=0) reason="Server refused this item";
            bool allowed = token.Length!=0 || !root.TryGetProperty("giving",out var policy) ||
                policy.ValueKind==JsonValueKind.True;
            bool containers=root.TryGetProperty("containers",out var flag) && flag.ValueKind==JsonValueKind.Number &&
                flag.TryGetInt32(out var version) && version==1;
            Part[] parts=null;
            if(root.TryGetProperty("parts",out var children))
            {
                int size=children.GetArrayLength();
                if(size>499 || size>0 && (state!="ok" || n!=1))return false;
                parts=new Part[size];
                int j=0;
                foreach(var child in children.EnumerateArray())
                {
                    var id=child.GetProperty("id").GetString();
                    var tpl=child.GetProperty("tpl").GetString();
                    var amount=child.GetProperty("count").GetInt32();
                    if(!Id(id) || !Id(tpl) || !seen.Add(id) || amount<1)return false;
                    parts[j++]=new(id,tpl,amount);
                }
            }
            reply=new Receipt(state,reason,rows,allowed,containers,parts);
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or OverflowException or FormatException or ArgumentException)
        { return false; }
    }
    internal static bool Ready(string json) => Read(json,"",null,out var r,out _) && r.State=="unknown" && r.Giving;
    internal bool Connect(string json)
    {
        if(Epoch!=null || !Read(json,"",null,out var reply,out var epoch) || reply.State!="unknown" || epoch==null)return false;
        if(!reply.Giving) { GivingDisabled=true; return false; }
        if(apart && where.Exact && !reply.Containers) return false;
        GivingDisabled=false;
        Epoch=epoch;
        return true;
    }
    internal bool ServerChanged(string json) => Epoch!=null && Read(json,Token,Template,out _,out var epoch)
        && epoch!=null && epoch!=Epoch;
    internal bool Parse(string json,out Receipt r)
    {
        if(!Read(json,Token,Template,out r,out var epoch) || Epoch!=null && Epoch!=epoch) { r=default;return false; }
        if(r.State!="ok") return true;
        if(copyId!=null && r.Rows.Any(row=>row.Id.Equals(copyId,StringComparison.OrdinalIgnoreCase)) ||
           !apart && where.Merge!=null && (r.Rows.Length!=1 || !r.Rows[0].Id.Equals(where.Merge,StringComparison.OrdinalIgnoreCase)) ||
           (apart || where.X.HasValue || where.Exact) && r.Rows.Length!=1 ||
           apart && (r.Rows[0].Slot!="hideout" || r.Rows[0].X==null || r.Rows[0].Parent==where.Parent ||
                     r.Rows[0].Id==where.Merge) ||
           !apart && where.Exact && !where.At(r.Rows[0])) { r=default;return false; }
        return true;
    }

    internal bool Differs(Receipt r,IReadOnlyDictionary<string,int> before,int expected)
    {
        if (expected<1 || r.State!="ok" || before==null || r.Rows is not {Length:>0}) return false;
        long total=0;int fresh=0;
        foreach(var row in r.Rows)
        {
            bool had=before.TryGetValue(row.Id,out var old);
            if (had && (apart || where.Merge==null && (where.X.HasValue || where.Exact) || old<1 || row.Count<=old) ||
                !apart && (!had && where.Merge!=null || where.MergeCount!=null && old!=where.MergeCount)) return false;
            if (!had && ++fresh>1) return false;
            total+=row.Count-old;
        }
        return total==expected;
    }
    internal enum Result { Delivered, Temporary, Missing, Changed }
    internal static Result CheckDestination(Row staged,Destination wanted,Func<string,Row?> find)
    {
        if(find==null || !wanted.Valid || !wanted.Exact || staged.Count<=0) return Result.Changed;
        var item=find(staged.Id);
        if(item==staged) return Result.Temporary;
        if(wanted.Merge is {} stack)
        {
            if(item!=null || find(stack) is not {} target || target.Tpl!=staged.Tpl ||
                target.Id!=stack || !wanted.At(target)) return Result.Changed;
            if(target.Count==wanted.MergeCount) return Result.Missing;
            return target.Count==(long)wanted.MergeCount.Value+staged.Count ? Result.Delivered : Result.Changed;
        }
        if(!item.HasValue) return Result.Missing;
        var row=item.Value;
        return row.Id==staged.Id && row.Tpl==staged.Tpl && row.Count==staged.Count && wanted.At(row)
            ? Result.Delivered : Result.Changed;
    }

    internal bool Seen(string json,out Dictionary<string,Row> now)
    {
        now=null;
        if(string.IsNullOrEmpty(json) || json.Length>1048576)return false;
        try
        {
            using var d=JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth=10, AllowDuplicateProperties=false });
            var root=d.RootElement;
            if(root.GetProperty("v").GetInt32()!=1 || root.GetProperty("requestId").GetString()!=Token || root.GetProperty("epoch").GetString()!=Epoch ||
                root.GetProperty("now") is not {ValueKind:JsonValueKind.Array} list)return false;
            var all=new Dictionary<string,Row>(StringComparer.OrdinalIgnoreCase);
            foreach(var r in list.EnumerateArray())
            {
                var id=r.GetProperty("id").GetString();
                if(!Id(id) || !all.TryAdd(id,new(id,r.GetProperty("tpl").GetString(),r.GetProperty("count").GetInt32(),r.GetProperty("parentId").GetString(),
                    r.GetProperty("slotId").GetString(),NullableInt(r,"x"),NullableInt(r,"y"),r.GetProperty("rotate").GetBoolean())))return false;
            }
            now=all;
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or OverflowException or FormatException or ArgumentException)
        { return false; }
    }
    internal string LookQuery(IEnumerable<string> ids) => JsonSerializer.Serialize(new { requestId=Token,look=ids });
    internal static bool Same(IEnumerable<string> ids,IReadOnlyDictionary<string,Row> server,Func<string,Row?> client) =>
        server!=null && ids.All(id=>(server.TryGetValue(id,out var row)?row:(Row?)null)==client(id));
    internal const string BackAction="XicarusJeiBack";
    internal string BackBody(string merge) => JsonSerializer.Serialize(new { Action=BackAction,requestId=Token,epoch=Epoch,mergeId=merge });

    internal static bool Complete(Receipt r,IEnumerable<Part> actual)
    {
        if(r.State!="ok" || r.Parts is not {Length:>0})return r.State=="ok";
        if(actual==null)return false;
        var missing=r.Parts.ToHashSet();
        if(missing.Count!=r.Parts.Length)return false;
        foreach(var part in actual)if(!missing.Remove(part))return false;
        return missing.Count==0;
    }

    internal static bool Matches(Receipt r,Func<string,Row?> find)
    {
        if (r.State!="ok" || r.Rows is not {Length:>0} || find==null) return false;
        foreach(var row in r.Rows) if (find(row.Id)!=row) return false;
        return true;
    }
}
