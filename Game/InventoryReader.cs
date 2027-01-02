using GameHelper;
using GameHelper.RemoteEnums;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameOffsets.Objects.States.InGameState;
using GameOffsets.Natives;
using System.Runtime.CompilerServices;
using System.Reflection;

namespace Poe2Inventory;

public sealed partial class Poe2InventoryCore
{
    private readonly record struct ScanResult(string Text, bool Ready = false);

    private static readonly ConstructorInfo? CreateItem=typeof(Item).GetConstructor(
        BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[typeof(nint)],null);

    private GameHelper.RemoteObjects.UiElement.UiElementBase ActivePanel =>
        stash?Core.States.InGameStateObject.GameUi.LeftPanel:Core.States.InGameStateObject.GameUi.RightPanel;
    private string stashInfo="";
    private InventoryStruct? ActiveBag(out bool merchant)
    {
        merchant=false;
        if(!stash)return MainBag();
        // During a sort only the tab verified at startup is eligible.
        if(actions.Count>0)
        {
            foreach(var row in InventoryRows())
                if(Read(row.InventoryPtr0,out InventoryStruct current) && current.ItemList.First==activeList &&
                    current.TotalBoxes.X==width && current.TotalBoxes.Y==height)return current;
            return null;
        }
        var candidates=new Dictionary<nint,(InventoryStruct Bag,int Id)>();
        var sizes=new HashSet<string>();
        foreach(var row in InventoryRows())
        {
            if(!Read(row.InventoryPtr0,out InventoryStruct bag))continue;
            var size=bag.TotalBoxes;
            if(size.X>=10 && size.Y>=10)sizes.Add($"{size.X}x{size.Y}");
            if(!Planner.IsStash(size.X,size.Y) || bag.ItemList.TotalElements(8)!=size.X*size.Y || bag.ItemList.First==0)continue;
            candidates.TryAdd(bag.ItemList.First,(bag,row.InventoryId));
        }
        stashInfo=$"stash candidates={candidates.Count}, grids={string.Join(",",sizes)}";
        if(candidates.Count==0)return null;
        var visible=VisibleItemAddresses();
        InventoryStruct? match=null;
        foreach(var (bag,id) in candidates.Values)
        {
            var found=new HashSet<nint>();
            bool valid=true;
            for(int i=0;i<bag.TotalBoxes.X*bag.TotalBoxes.Y;i++)
            {
                if(!Read(bag.ItemList.First+i*8,out nint slot)){valid=false;break;}
                if(slot==0)continue;
                if(!Read(slot,out InventoryItemStruct entry)||entry.Item==0||!visible.Contains(entry.Item))
                {valid=false;break;}
                found.Add(entry.Item);
            }
            if(!valid || found.Count==0)continue;
            if(match!=null){stashInfo+=" ambiguous";return null;}
            match=bag;
            // Ange's Shop tabs use the high bit in the server inventory ID.
            merchant=id<0;
        }
        return match;
    }

    private static bool Read<T>(nint address,out T value) where T:unmanaged
    {
        value=default;
        return address!=0 && Core.Process.TryRead<T>(address,out value);
    }
    private static IEnumerable<InventoryArrayStruct> InventoryRows()
    {
        var server=Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject.Address;
        if(!Read(server,out ServerDataOffsets data) || data.PlayerServerDataPtr.TotalElements(8)<1 ||
            !Read(data.PlayerServerDataPtr.First,out nint ptr) || !Read(ptr,out ServerDataStructure player))yield break;
        var list=player.PlayerInventories;
        int stride=Unsafe.SizeOf<InventoryArrayStruct>();
        var count=list.TotalElements(stride);
        if(count is <1 or >512)yield break;
        for(int i=0;i<count;i++)
            if(Read(list.First+i*stride,out InventoryArrayStruct row) && row.InventoryPtr0!=0)
                yield return row;
    }
    private static InventoryStruct? MainBag(InventoryName inventory=InventoryName.MainInventory1)
    {
        foreach(var row in InventoryRows())
            if(row.InventoryId==(int)inventory && Read(row.InventoryPtr0,out InventoryStruct bag))return bag;
        return null;
    }
    private ScanResult Scan()
    {
        if(ActiveBag(out bool merchant) is not {} bag)
            return new(stash ? "Waiting for visible stash or Merchant's Tab" : "Waiting for main inventory");
        merchantTab=merchant;
        if(stash && !Planner.IsStash(bag.TotalBoxes.X,bag.TotalBoxes.Y))
            return new($"Unsupported stash {bag.TotalBoxes.X} x {bag.TotalBoxes.Y}");
        if(activeList!=bag.ItemList.First)
        {
            if(stash){tabLocks.Clear();showTarget=false;message="";}
            activeList=bag.ItemList.First;
            items.Clear();
            plan=null;
            buttonAnchor=null;
            gridCheck=0;
        }
        int w=bag.TotalBoxes.X,h=bag.TotalBoxes.Y;
        if(w is <1 or >24 || h is <1 or >24 || bag.ItemList.TotalElements(8)!=w*h)
            return new($"Unexpected grid {w} x {h}");
        var cells=new Dictionary<nint,List<int>>();
        for(int i=0;i<w*h;i++)
        {
            if(!Read(bag.ItemList.First+i*8,out nint slot))return new("Reading slots...");
            if(slot==0)continue;
            if(!cells.TryGetValue(slot,out var indexes))cells[slot]=indexes=[];
            indexes.Add(i);
        }
        var previousById = items.ToDictionary(item => item.Id);
        var snapshotIds = new HashSet<long>();
        var snapshot = new List<Piece>(cells.Count);
        foreach(var (slot,indexes) in cells)
        {
            if(!Read(slot,out InventoryItemStruct entry)||entry.Item==0)return new("Updating items...");
            int x=indexes[0]%w,y=indexes[0]/w;
            int dx=indexes.Max(i=>i%w)-x+1,dy=indexes.Last()/w-y+1;
            if(dx*dy!=indexes.Count || indexes.Any(i=>i%w<x))return new("Updating grid...");
            var path = previousById.GetValueOrDefault(entry.Item)?.Path;
            if(path==null && CreateItem?.Invoke([entry.Item]) is Item entity)path=entity.Path;
            if(string.IsNullOrEmpty(path))return new("Waiting for item metadata");
            if (!snapshotIds.Add(entry.Item)) return new("Updating grid...");
            snapshot.Add(new Piece(entry.Item,path,x,y,dx,dy));
        }
        // Keep the landing instruction visible while an item is on the cursor.
        if(snapshot.Count==items.Count-1 && Environment.TickCount64<holdUntil && heldStep is {} prior)
        {
            if(snapshot.All(items.Contains) && !snapshot.Any(i=>i.Id==prior.From.Id))
                return new($"Place {prior.From.Group} at {prior.To.Cell}");
            if(prior.ReturnTo is {} displaced && snapshot.Contains(prior.To)
                && !snapshot.Any(i=>i.Id==displaced.Id) && snapshot.All(i=>i==prior.To || items.Contains(i)))
                return new($"Place {displaced.Group} at {displaced.Cell}");
        }
        if(stash && items.SequenceEqual(snapshot) && refresh!=0 && scan.Ready)return scan;
        width=w;
        height=h;
        items=snapshot;
        locked.RemoveWhere(id => !snapshotIds.Contains(id));
        Replan();
        return new($"{w} x {h}    /    {items.Count} items    /    {w*h-items.Sum(i=>i.W*i.H)} free cells", Ready: true);
    }
}
