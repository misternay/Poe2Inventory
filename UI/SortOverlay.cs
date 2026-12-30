using GameHelper;
using GameHelper.Plugin;
using GameOffsets.Objects.UiElement;
using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;

namespace Poe2Inventory;

public sealed partial class Poe2InventoryCore
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    private nint lastGame;
    private long requestedAt,focusAttempt,gridCheck;
    private Vector2? buttonAnchor;
    private nint anchorPanel;
    private bool GameActive()
    {
        var hwnd=GetForegroundWindow();
        GetWindowThreadProcessId(hwnd,out uint pid);
        if(hwnd==0 || pid==0 || pid!=Core.Process.Pid)return false;
        lastGame=hwnd;
        return true;
    }
    private bool RestoreGame(long now)
    {
        if(GameActive())return true;
        GetWindowThreadProcessId(GetForegroundWindow(),out uint owner);
        if(owner!=Environment.ProcessId || now<focusAttempt)return false;
        if(lastGame==0 && Core.Process.Pid!=0)
        {
            using var process=System.Diagnostics.Process.GetProcessById((int)Core.Process.Pid);
            lastGame=process.MainWindowHandle;
        }
        focusAttempt=now+250;
        GetWindowThreadProcessId(lastGame,out uint pid);
        if(lastGame!=0 && pid!=0 && pid==Core.Process.Pid)SetForegroundWindow(lastGame);
        return false;
    }
    private bool autoGrid;
    private nint gridNode;
    private Vector2 gridOrigin,gridSize;
    private IEnumerable<nint> VisibleNodes()
    {
        Queue<nint> queue=new();
        queue.Enqueue(ActivePanel.Address);
        HashSet<nint> seen=[];
        while(queue.Count>0 && seen.Count<(width==24?10000:2400))
        {
            var address=queue.Dequeue();
            if(address==0 || !seen.Add(address) || !Read(address,out UiElementBaseOffset node) ||
               node.Self!=address || !UiElementBaseFuncs.IsVisibleChecker(node.Flags))continue;
            int count=(int)node.ChildrensPtr.TotalElements(8);
            if(count is <0 or >1024)continue;
            for(int i=0;i<count;i++)
                if(Read(node.ChildrensPtr.First+8*i,out nint child)&&child!=0)queue.Enqueue(child);
            yield return address;
        }
    }
    private HashSet<nint> VisibleItemAddresses()
    {
        var result=new HashSet<nint>();
        foreach(var address in VisibleNodes())
            if(Read(address+1248,out nint entity) && entity!=0)result.Add(entity);
        return result;
    }
    private bool DetectGrid()
    {
        var right=ActivePanel;
        var candidates=new List<(nint Address,Vector2 Origin,Vector2 Size)>();
        var tiles=new Dictionary<long,Vector2>();
        var itemsById = items.ToDictionary(item => item.Id);
        foreach(var address in VisibleNodes())
        {
            if(!PluginUiElementReflection.TryGetAbsoluteRect(address,out var pos,out var size))continue;
            if(size.X>180 && Math.Abs(size.X/width-size.Y/height)<size.X/240 && pos.X>=right.Position.X-5)
                candidates.Add((address,pos,size));
            if(size.X>10 && size.Y>10 && Read(address+1248,out nint entity) && itemsById.ContainsKey(entity))
                tiles.TryAdd(entity,pos+size/2);
        }
        if(stash && tiles.Count!=items.Count)
        {
            message=$"Stash verification: {tiles.Count}/{items.Count} visible";
            return false;
        }
        // Some layouts expose item tiles but no dedicated grid rectangle.
        // Infer pitch only from separated tile centres on both axes.
        if(!stash && tiles.Count>=3)
        {
            var points=items.Where(p=>tiles.ContainsKey(p.Id))
                .Select(p=>(Slot:new Vector2(p.X+p.W*.5f,p.Y+p.H*.5f),Screen:tiles[p.Id])).ToArray();
            var left=points.MinBy(p=>p.Slot.X);
            var far=points.MaxBy(p=>p.Slot.X);
            var top=points.MinBy(p=>p.Slot.Y);
            var bottom=points.MaxBy(p=>p.Slot.Y);
            if(far.Slot.X-left.Slot.X>=3 && bottom.Slot.Y-top.Slot.Y>=2)
            {
                float sx=(far.Screen.X-left.Screen.X)/(far.Slot.X-left.Slot.X);
                float sy=(bottom.Screen.Y-top.Screen.Y)/(bottom.Slot.Y-top.Slot.Y);
                var start=new Vector2(left.Screen.X-left.Slot.X*sx,top.Screen.Y-top.Slot.Y*sy);
                if(sx>15 && Math.Abs(sx-sy)<sx*.04f && start.X>=right.Position.X-5)
                    candidates.Add((0,start,new Vector2(sx*width,sy*height)));
            }
        }
        foreach(var candidate in candidates.OrderBy(c=>Math.Abs(c.Size.X/width-c.Size.Y/height)))
        {
            var cell=candidate.Size/new Vector2(width,height);
            if(tiles.Count==0 || tiles.Any(pair=>{
                var item = itemsById[pair.Key];
                var center=candidate.Origin+cell*new Vector2(item.X+item.W*.5f,item.Y+item.H*.5f);
                return Vector2.Distance(center,pair.Value)>cell.X*.16f;
            }))continue;
            bounds=Core.Process.WindowArea;
            var end=candidate.Origin+candidate.Size;
            if(stash && (end.X>right.Position.X+right.Size.X+5 || candidate.Origin.Y<right.Position.Y))continue;
            if(end.X>bounds.Width+1 || end.Y>bounds.Height+1 || candidate.Origin.Y<0)continue;
            gridNode=candidate.Address;
            gridOrigin=candidate.Origin;
            gridSize=candidate.Size;
            dx=cell.X;
            dy=cell.Y;
            first=new(bounds.X+(int)Math.Round(gridOrigin.X+dx/2),bounds.Y+(int)Math.Round(gridOrigin.Y+dy/2));
            if(gridNode==0)
            {
                gridNode=right.Address;
                if(!PluginUiElementReflection.TryGetAbsoluteRect(gridNode,out gridOrigin,out gridSize))continue;
            }
            buttonAnchor=candidate.Origin+new Vector2(stash?0:candidate.Size.X,-5);
            autoGrid=true;
            return true;
        }
        message=stash?"Stash grid unverified":$"Grid unverified ({tiles.Count} items). F7: mark A1, then L5";
        return false;
    }
    private bool GridVisible()
    {
        if(!stash)return true;
        var node=Core.States.InGameStateObject.GameUi.GetPanelAt(gridNode);
        return node!=null && node.IsVisible;
    }
    private bool StableGrid()=>!autoGrid ||
        (GridVisible() && PluginUiElementReflection.TryGetAbsoluteRect(gridNode,out var origin,out var size) &&
         Vector2.Distance(origin,gridOrigin)<1 && Vector2.Distance(size,gridSize)<1);
    private void DrawSortButton()
    {
        if(!PanelOpen()){buttonAnchor=null;gridCheck=0;return;}
        bool busy=actions.Count>0 || requestedAt!=0;
        if(busy && buttonAnchor is {} fixedAnchor)
        {
            Toolbar(fixedAnchor,true);
            return;
        }
        var right=ActivePanel;
        if(anchorPanel!=right.Address || bounds!=Core.Process.WindowArea)
        {
            anchorPanel=right.Address;
            buttonAnchor=null;
            gridCheck=0;
        }
        if(calibration==2 && bounds==Core.Process.WindowArea)
            buttonAnchor=new Vector2(first.X-bounds.X+11.5f*dx,first.Y-bounds.Y-dy/2-4);
        else if(items.Count>0 && Environment.TickCount64>=gridCheck &&
            (buttonAnchor==null || !StableGrid()))
        {
            gridCheck=Environment.TickCount64+1200;
            buttonAnchor=null;
            string oldMessage=message;
            try{DetectGrid();}
            catch(Exception){buttonAnchor=null;}
            if(!stash || buttonAnchor!=null)message=oldMessage;
        }
        if(stash && buttonAnchor==null && message=="")message="Check stash grid";
        var anchor=buttonAnchor??(right.Position+right.Size*new Vector2(stash?0:1,.56f));
        Toolbar(anchor,busy);
    }
}
