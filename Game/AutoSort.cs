using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteEnums;
using GameOffsets.Objects.States.InGameState;
using System.Runtime.InteropServices;
using System.Drawing;

namespace Poe2Inventory;

public sealed partial class Poe2InventoryCore
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint dx,uint dy,uint data,nuint extra);
    static bool Down(int k)=>GetAsyncKeyState(k)<0;
    private bool f7,f8;
    private Point first,aim;
    private Rectangle bounds;
    private int calibration;
    private float dx,dy;
    private string message="F7: mark A1 center, then L5 center";
    private nint gameWindow,panel;
    private long due,timeout;
    private int clicks;
    private readonly Queue<ActionStep> actions=new();
    private List<Piece> expected=[];
    private Piece? held;
    private bool aiming;
    private bool merchantSortConfirmed;
    private bool PanelOpen()
    {
        var ui=Core.States.InGameStateObject.GameUi;
        return ui.LeftPanel.IsVisible==stash && (ui.RightPanel.IsVisible || (stash && merchantTab)) &&
            !ui.IsPauseMenuOpen;
    }
    private void Stop(string reason)
    {
        requestedAt=0;
        actions.Clear();
        addresses.Clear();
        justPlaced=null;
        message=reason;
        refresh=0;
        aiming=false;
        held=null;
    }
    private void Mark()
    {
        if(!PanelOpen() || !GetCursorPos(out var point)){message="Open inventory only, then press F7";return;}
        if(calibration!=1 || bounds!=Core.Process.WindowArea)
        {
            bounds=Core.Process.WindowArea;
            if(!bounds.Contains(point) || point.X<bounds.Left+bounds.Width/2){message="Mark A1 in the right panel";return;}
            first=point;
            calibration=1;
            message="F7: mark center of L5";
            return;
        }
        dx=(point.X-first.X)/11f;
        dy=(point.Y-first.Y)/4f;
        if(!bounds.Contains(point)||dx<15||dy<15||Math.Abs(dx-dy)>dx*.08f)
        {
            calibration=0;
            message="Invalid spacing. F7: mark A1 again";
            return;
        }
        autoGrid=false;
        calibration=2;
        message="F8: sort   |   Esc: stop   |   F7: recalibrate";
    }
    private string mismatch="";
    private readonly Dictionary<long,long> addresses=new();
    private Piece? justPlaced;
    private long AddressOf(Piece piece)=>addresses.GetValueOrDefault(piece.Id,piece.Id);

    private Task release=Task.CompletedTask;
    private static async Task ClickOnce()
    {
        mouse_event(2,0,0,0,0);
        try { await Task.Delay(65).ConfigureAwait(false); }
        finally { mouse_event(4,0,0,0,0); }
    }

    private bool BoardMatches(List<Piece> board,Piece? cursor)
    {
        mismatch="Main inventory unreadable";
        if(ActiveBag(out _) is not {} bag || bag.ItemList.First!=activeList || bag.TotalBoxes.X!=width || bag.TotalBoxes.Y!=height ||
            bag.ItemList.TotalElements(8)!=width*height)return false;
        long replacement=0;
        long landingAddress=0;
        bool Confirm()
        {
            if(replacement!=0)addresses[justPlaced!.Id]=replacement;
            return true;
        }
        var cells=Planner.Cells(board,width,height);
        for(int i=0;i<cells.Length;i++)
        {
            int x=i%width,y=i/width;
            var piece=cells[i];
            if(!Read(bag.ItemList.First+i*8,out nint slot))return false;
            if(slot==0 && piece==null)continue;
            if(slot==0){mismatch=$"Expected item missing at {piece!.Cell}";return false;}
            if(piece==null){mismatch=$"Expected empty cell {(char)('A'+x)}{y+1} still occupied";return false;}
            if(!Read(slot,out InventoryItemStruct entry)||entry.Item==0)return false;
            if(piece.Id==justPlaced?.Id)
            {
                if(landingAddress!=0 && landingAddress!=entry.Item)return false;
                landingAddress=entry.Item;
                if(replacement!=0)continue;
            }
            if(entry.Item==AddressOf(piece))continue;
            mismatch=$"Item identity changed at {piece.Cell}";
            // A placement can recreate the entity. Only the destination may change address.
            if(piece.Id!=justPlaced?.Id || !piece.Same(justPlaced) ||
                board.Any(other=>other.Id!=piece.Id && AddressOf(other)==entry.Item) ||
                !PluginUiElementReflection.TryValidateItemAddress(entry.Item,out string actualPath,out _) ||
                actualPath!=piece.Path)return false;
            replacement=entry.Item;
        }
        mismatch="Cursor inventory unreadable";
        var hand=MainBag(InventoryName.Cursor1);
        if(hand==null)return false;
        var list=hand.Value.ItemList;
        var count=list.TotalElements(8);
        if(count<0||count>60)return false;
        for(int i=0;i<count;i++)
        {
            if(!Read(list.First+i*8,out nint slot))return false;
            if(slot==0)continue;
            if(cursor==null){mismatch="Cursor still occupied";return false;}
            if(!Read(slot,out InventoryItemStruct entry)||entry.Item==0)return false;
            if(entry.Item==landingAddress)return false;
            if(entry.Item==AddressOf(cursor))return Confirm();
            // Only accept a cursor-specific entity after the entire bag matches the pickup.
            mismatch="Different item on cursor";
            return !board.Any(p=>AddressOf(p)==entry.Item) &&
                PluginUiElementReflection.TryValidateItemAddress(entry.Item,out string path,out _) &&
                path==cursor.Path && Confirm();
        }
        if(cursor!=null)mismatch="Pickup removed item but Cursor1 is empty";
        return cursor==null && Confirm();
    }
    private void StartSort()
    {
        if(!PanelOpen()){message="Open inventory only";return;}
        var listBefore=activeList;
        scan = Scan();
        if(stash && activeList!=listBefore){message="Tab changed. Check plan first.";return;}
        if (!scan.Ready)
        {
            message = scan.Text;
            return;
        }
        if(stash && merchantTab!=merchantSortConfirmed)
        {
            message="Tab changed. Review the sort again.";
            return;
        }
        if(remaining==0 && plan!=null){message="Already grouped";return;}
        if(stash || calibration!=2 || bounds!=Core.Process.WindowArea)
        {
            calibration=0;
            if(!DetectGrid())return;
        }
        GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
        if(pid!=Core.Process.Pid){message="Focus the game and retry";return;}
        if(MainBag(InventoryName.Cursor1)==null){message="Cursor inventory unavailable";return;}
        if(!PanelOpen() || (stash?!Planner.IsStash(width,height):width!=12 || height!=5) || plan==null || !BoardMatches(items,null))
        {message="Open inventory only and empty your cursor";return;}
        var steps=Planner.Route(items,plan,width,height,directOnly:merchantTab);
        if(steps==null || (merchantTab && steps.Count!=remaining*2))
        {message="No complete route. Make space first.";return;}
        if(steps.Count==0){message="Already grouped";return;}
        addresses.Clear();
        justPlaced=null;
        expected=items.ToList();
        gameWindow=GetForegroundWindow();
        panel=ActivePanel.Address;
        clicks=0;
        foreach(var step in steps)actions.Enqueue(step);
        due=Environment.TickCount64+150;
        timeout=due+2600;
        message="Sorting... Esc to stop";
    }
    private void TickSort()
    {
        if(!release.IsCompleted)return;
        bool mark=Down(0x76),start=Down(0x77);
        bool markNow=mark&&!f7,startNow=start&&!f8;
        f7=mark;f8=start;
        if(actions.Count==0)
        {
            if(requestedAt!=0)
            {
                long age=Environment.TickCount64-requestedAt;
                if(Down(27)){Stop("Cancelled by Esc");return;}
                var active=GetForegroundWindow();
                GetWindowThreadProcessId(active,out uint owner);
                if(active!=0 && owner!=Environment.ProcessId && owner!=Core.Process.Pid)
                {Stop("Another application has focus");return;}
                if(age>3500){requestedAt=0;message="Game focus unavailable. Press F8 in game.";return;}
                if(age<120 || Down(1) || !RestoreGame(Environment.TickCount64))return;
                if(!PanelOpen())
                {
                    message="Waiting for inventory panel";
                    if(age>1400)Stop("Open inventory only and retry");
                    return;
                }
                requestedAt=0;
                StartSort();
                return;
            }
            if(!GameActive())return;
            if(markNow && !stash)Mark();
            else if(startNow && !stash)StartSort();
            return;
        }
        if(Down(27)||Down(0x5b)||Down(0x5c)||Down(16)||Down(17)||Down(18)||Down(1)||Down(2)||
            GetForegroundWindow()!=gameWindow || bounds!=Core.Process.WindowArea || !PanelOpen() ||
            ActivePanel.Address!=panel)
        {Stop("Stopped. Check cursor and inventory.");return;}
        long now=Environment.TickCount64;
        if(now<due)return;
        if(now>timeout)
        {
            Stop(aiming?"Item under pointer did not match. Recheck grid.":$"Step {clicks}: {mismatch}");
            return;
        }
        if(!StableGrid()){Stop("Inventory moved");return;}
        if(!BoardMatches(expected,held)){due=now+12;return;}
        var step=actions.Peek();
        if(step.Tile==null){Stop("Sort complete");return;}
        if(!aiming)
        {
            var p=step.Tile;
            aim=new Point(first.X+(int)Math.Round((p.X+(p.W-1)*.5)*dx),first.Y+(int)Math.Round((p.Y+(p.H-1)*.5)*dy));
            if(!bounds.Contains(aim)||!SetCursorPos(aim.X,aim.Y)){Stop("Invalid target");return;}
            aiming=true;
            due=now+16;
            return;
        }
        if(!GetCursorPos(out var actual)||Math.Abs(actual.X-aim.X)>2||Math.Abs(actual.Y-aim.Y)>2)
        {Stop("Mouse moved during sort");return;}
        if(WindowFromPoint(actual)!=gameWindow)
        {
            GetWindowThreadProcessId(WindowFromPoint(actual),out uint owner);
            if(owner==Environment.ProcessId && now<timeout-200){due=now+12;return;}
            Stop("Inventory covered by another window");
            return;
        }
        if(held==null)
        {
            var ui=Core.States.InGameStateObject.GameUi.Address;
            if(!Read(ui+144,out nint context)||context==0||!Read(context+1904,out nint owner)||owner==0||
                !Read(owner+1248,out nint entity)||entity!=AddressOf(step.Tile)){due=now+12;return;}
        }
        justPlaced=held==null?null:step.Tile;
        release=ClickOnce();
        actions.Dequeue();
        clicks++;
        expected=step.After;
        held=step.HeldAfter;
        aiming=false;
        due=now;
        timeout=due+2600;
        message=$"Sorting: {clicks} clicks   |   Esc to stop";
        if(actions.Count==0)actions.Enqueue(new(null,null,expected));
    }
}
