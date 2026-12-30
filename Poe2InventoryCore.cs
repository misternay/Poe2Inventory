using GameHelper;
using GameHelper.Plugin;
using GameHelper.RemoteEnums;
using GameHelper.RemoteObjects.States.InGameStateObjects;
using GameOffsets.Objects.States.InGameState;
using GameOffsets.Natives;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Numerics;
using ImGuiNET;
namespace Poe2Inventory;

public sealed class InventorySettings:IPSettings {}
public sealed partial class Poe2InventoryCore:PCore<InventorySettings>
{
    private static readonly string PluginVersion = typeof(Poe2InventoryCore).Assembly.GetName().Version!.ToString(3);
    private bool show=false;
    private bool stash;
    private bool showTarget;
    private int CellSize=>height==24?Math.Clamp((int)(ImGui.GetIO().DisplaySize.Y-310)/24,14,25):31;
    private nint activeList;
    private readonly HashSet<long> bagLocks=[];
    private readonly HashSet<long> tabLocks=[];
    private HashSet<long> locked=>stash?tabLocks:bagLocks;
    private GameHelper.RemoteObjects.UiElement.UiElementBase ActivePanel =>
        stash?Core.States.InGameStateObject.GameUi.LeftPanel:Core.States.InGameStateObject.GameUi.RightPanel;
    private string stashInfo="";
    private InventoryStruct? ActiveBag()
    {
        if(!stash)return MainBag();
        // During a sort only the tab verified at startup is eligible.
        if(actions.Count>0)
        {
            foreach(var row in InventoryRows())
                if(Read(row.InventoryPtr0,out InventoryStruct current) && current.ItemList.First==activeList &&
                    current.TotalBoxes.X==width && current.TotalBoxes.Y==height)return current;
            return null;
        }
        var candidates=new Dictionary<nint,InventoryStruct>();
        var sizes=new HashSet<string>();
        foreach(var row in InventoryRows())
        {
            if(!Read(row.InventoryPtr0,out InventoryStruct bag))continue;
            var size=bag.TotalBoxes;
            if(size.X>=10 && size.Y>=10)sizes.Add($"{size.X}x{size.Y}");
            if(!Planner.IsStash(size.X,size.Y) || bag.ItemList.TotalElements(8)!=size.X*size.Y || bag.ItemList.First==0)continue;
            candidates.TryAdd(bag.ItemList.First,bag);
        }
        stashInfo=$"stash candidates={candidates.Count}, grids={string.Join(",",sizes)}";
        if(candidates.Count==0)return null;
        var visible=VisibleItemAddresses();
        InventoryStruct? match=null;
        foreach(var bag in candidates.Values)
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
        }
        return match;
    }

    private void SelectPanel()
    {
        var ui=Core.States.InGameStateObject.GameUi;
        bool left=ui.LeftPanel.IsVisible && ui.RightPanel.IsVisible;
        if(left==stash)return;
        if(actions.Count>0 || requestedAt!=0)Stop("Panel changed");
        stash=left;
        showTarget=false;
        activeList=0;
        scan = new("Updating");
        items.Clear();
        plan=null;
        next=null;
        heldStep=null;
        calibration=0;
        autoGrid=false;
        buttonAnchor=null;
        refresh=gridCheck=0;
        message="";
    }
    private string priority="";
    private bool columns;
    private Move? next;
    private long holdUntil;
    private Move? heldStep;
    private int remaining;
    private bool smallOnly;
    private void Replan()
    {
        smallOnly=false;
        plan=mode==LayoutMode.Compact
            ? Planner.Pack(items,width,height,locked,priority,columns,value=>smallOnly=value)
            : Planner.ByType(items,width,height,locked,priority,mode,rightEdge,bottomEdge,columns);
        next=plan==null?null:Planner.Next(items,plan,width,height);
        heldStep=next;
        holdUntil=Environment.TickCount64+5000;
        remaining=plan?.Count(p=>!items.Any(i=>i.Id==p.Id && i.Same(p)))??0;
    }
    private long refresh;
    private List<Piece> items=[];
    private List<Piece>? plan;

    private int width,height;
    private readonly record struct ScanResult(string Text, bool Ready = false);
    private ScanResult scan = new("Waiting for character");
    private string previous="";
    private static readonly ConstructorInfo? CreateItem=typeof(Item).GetConstructor(
        BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[typeof(nint)],null);
    public override void OnEnable(bool isGameOpened)
    {
        show = false;
        refresh = 0;
        requestedAt = 0;
        message = "";
        scan = new("Waiting for character");
        LoadLayout();
    }
    public override void OnDisable(){Stop("Disabled");calibration=0;items.Clear();locked.Clear();plan=null;previous="";}

    public override void DrawSettings()
    {
        ImGui.TextColored(Mint, $"Poe2Inventory v{PluginVersion}");
        ImGui.Checkbox("Show inventory planner",ref show);
        ImGui.TextWrapped(scan.Text);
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
        if(ActiveBag() is not {} bag)return new(stash ? "Waiting for visible normal or quad stash" : "Waiting for main inventory");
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
        var snapshot=new List<Piece>();
        foreach(var (slot,indexes) in cells)
        {
            if(!Read(slot,out InventoryItemStruct entry)||entry.Item==0)return new("Updating items...");
            int x=indexes[0]%w,y=indexes[0]/w;
            int dx=indexes.Max(i=>i%w)-x+1,dy=indexes.Last()/w-y+1;
            if(dx*dy!=indexes.Count || indexes.Any(i=>i%w<x))return new("Updating grid...");
            var path=items.FirstOrDefault(i=>i.Id==entry.Item)?.Path;
            if(path==null && CreateItem?.Invoke([entry.Item]) is Item entity)path=entity.Path;
            if(string.IsNullOrEmpty(path))return new("Waiting for item metadata");
            snapshot.Add(new Piece(entry.Item,path,x,y,dx,dy));
        }
        if(snapshot.Select(i=>i.Id).Distinct().Count()!=snapshot.Count)return new("Updating grid...");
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
        locked.RemoveWhere(id=>!items.Any(i=>i.Id==id));
        Replan();
        return new($"{w} x {h}    /    {items.Count} items    /    {w*h-items.Sum(i=>i.W*i.H)} free cells", Ready: true);
    }
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window,out uint processId);

    private bool PlannerHasFocus()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out uint owner);
        return owner==Environment.ProcessId || GameActive();
    }
    public override void DrawUI()
    {
        try { DrawFrame(); }
        catch(Exception error){Stop("UI error: "+error.GetType().Name);}
        finally
        {
            string diagnostic=$"v{PluginVersion} | stash={stash} {(stash?stashInfo:"")} | {scan.Text} | locked={locked.Count} | {message} | pending={requestedAt!=0} | queue={actions.Count}";
            if(previous!=diagnostic)
            {
                previous=diagnostic;
                try{File.WriteAllText(Path.Combine(DllDirectory,"status.txt"),diagnostic);}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
        }
    }
    private void DrawFrame()
    {
        if(actions.Count==0 && requestedAt==0)GameActive();
        if(Core.States.InGameStateObject.GameUi.Address!=0)SelectPanel();
        try{TickSort();}
        catch(Exception e){Stop("Stopped: "+e.GetType().Name);}
        if(!PlannerHasFocus())return;
        if(Core.States.InGameStateObject.GameUi.Address==0)return;

        if(!show && !PanelOpen())return;
        if(actions.Count==0 && requestedAt==0 && Environment.TickCount64>=refresh)
        {
            if(!stash || refresh==0){plan=null;next=null;scan = new("Updating");}
            refresh=Environment.TickCount64+450;
            try{scan = Scan();}
            catch(Exception e){scan = new("Inventory unavailable: " + e.GetType().Name);}
        }
        if(!scan.Ready)plan=null;
        if(!stash || scan.Ready || actions.Count>0)DrawSortButton();
        else if(PanelOpen())
            ImGui.GetForegroundDrawList().AddText(ActivePanel.Position+new Vector2(16,54),0xff80dbff,scan.Text);
        if(!show || actions.Count>0 || requestedAt!=0)return;
        DrawPlan();
    }
    private void DrawPlan()
    {
        PushTheme(12);
        var display=ImGui.GetIO().DisplaySize;
        float paneWidth=Math.Max(426,width*CellSize+48);
        float left=buttonAnchor is {} edge
            ?stash?edge.X+dx*width+12:edge.X-dx*width-paneWidth-12
            :(display.X-paneWidth)/2;
        ImGui.SetNextWindowPos(new Vector2(Math.Clamp(left,6,Math.Max(6,display.X-paneWidth-6)),24),ImGuiCond.Appearing);
        ImGui.SetNextWindowSizeConstraints(new Vector2(paneWidth,0),new Vector2(paneWidth,Math.Max(180,display.Y-48)));
        bool draw=ImGui.Begin(ContainerName+"   /   Group by type###Poe2Inventory",ref show,ImGuiWindowFlags.AlwaysAutoResize);
        try
        {
            if(!draw)return;
            ImGui.TextColored(Muted,scan.Text);
            ImGui.Separator();
            if(actions.Count>0)return;
            if (scan.Ready) DrawLayoutOptions();
            if(plan==null && scan.Ready)
            {
                Grid("Current",items,null,null);
                DrawLocks();
            }
            if(plan==null)
            {
                if(scan.Ready)ImGui.TextWrapped("No room for this layout. Try Compact or unlock items.");
                return;
            }
            if(smallOnly)ImGui.TextUnformatted("Limited space: grouping 1x1 items only");
            var move=next;
            if(move is {} step)
            {
                ImGui.TextColored(new(1,.78f,.32f,1),$"{step.From.Group}   {step.From.Cell}");
                ImGui.SameLine();
                ImGui.TextColored(new(.45f,.94f,.62f,1),$"->   {step.To.Cell}"+(step.Buffer?"  (temporary)":""));
            }
            else ImGui.TextUnformatted(remaining==0?"Grouped":"Make space for the next move.");
            if(move?.ReturnTo is {} landing)
                ImGui.TextColored(new(.56f,.8f,1,1),$"Swap: place displaced {landing.Group} at {landing.Cell}");
            ImGui.ProgressBar(items.Count==0?1f:1f-(float)remaining/items.Count,new Vector2(-1,ImGui.GetTextLineHeight()+6),
                $"{items.Count-remaining} / {items.Count} in place");
            if(stash || ImGui.GetIO().DisplaySize.Y<850)
            {
                float half=(ImGui.GetContentRegionAvail().X-6)/2;
                if(Choice("Current",!showTarget,half))showTarget=false;
                ImGui.SameLine();
                if(Choice("Target",showTarget,half))showTarget=true;
            }
            bool both=!stash && ImGui.GetIO().DisplaySize.Y>=850;
            if(both || !showTarget)Grid("Current",items,move?.From,move?.To);
            if(both || showTarget)Grid("Target",plan,null,move is {} m && !m.Buffer?m.To:null);
            DrawLocks();
        }
        finally{ImGui.End();PopTheme();}
    }
    private void DrawLocks()
    {
        ImGui.Separator();
        ImGui.TextColored(Amber,$"Locked  {locked.Count}");
        ImGui.SameLine();
        ImGui.TextColored(Muted,stash && showTarget?"Lock in Current":"Click item to toggle");
        ImGui.SameLine();
        ImGui.BeginDisabled(locked.Count==0);
        if(ImGui.Button("Unlock all"))
        {
            locked.Clear();
            refresh=0;
        }
        ImGui.EndDisabled();
    }

    private void Grid(string title,List<Piece> pieces,Piece? from,Piece? to)
    {
        if(!stash)ImGui.TextColored(Muted,title);
        var origin=ImGui.GetCursorScreenPos();
        var draw=ImGui.GetWindowDrawList();
        int size=CellSize;
        Vector2 Pos(int x,int y)=>origin+new Vector2(20+x*size,20+y*size);
        for(int x=0;x<width;x++)draw.AddText(origin+new Vector2(20+(size-7)/2+x*size,0),0xffbbbbaa,((char)('A'+x)).ToString());
        for(int y=0;y<height;y++)
        {
            draw.AddText(origin+new Vector2(0,20+(size-14)/2+y*size),0xffbbbbaa,(y+1).ToString());
            for(int x=0;x<width;x++)draw.AddRectFilled(Pos(x,y),Pos(x+1,y+1)-new Vector2(2),0xff302620,4);
        }
        foreach(var p in pieces)
        {
            var a=Pos(p.X,p.Y);
            var b=Pos(p.X+p.W,p.Y+p.H)-new Vector2(2);
            var group=p.Group;
            uint color=GroupColor(group);
            draw.AddRectFilled(a,b,color,4);
            if(size>=22)draw.AddRectFilled(a+new Vector2(2,4),new Vector2(a.X+4,b.Y-4),0x70ffffff,1);
            string label=group[..Math.Min(group.Length,size<20?1:2)];
            if(ImGui.CalcTextSize(group).X+10<b.X-a.X)label=group;
            if(ImGui.CalcTextSize(label).X>b.X-a.X)label=label[..1];
            draw.AddText((a+b-ImGui.CalcTextSize(label))/2,0xffffffff,label);
            if(title=="Target" && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(a,b))
                ImGui.SetTooltip($"{group}   {p.Cell}   {p.Path.Split('/').Last()}");
            if(title=="Current")
            {
                ImGui.SetCursorScreenPos(a);
                ImGui.InvisibleButton($"##slot{p.Id}",b-a,ImGuiButtonFlags.MouseButtonLeft|ImGuiButtonFlags.MouseButtonRight);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)||ImGui.IsItemClicked(ImGuiMouseButton.Left))
                {
                    if(!locked.Add(p.Id))locked.Remove(p.Id);
                    refresh=0;
                }
                if(ImGui.IsItemHovered())
                {
                    draw.AddRect(a,b,0xffffffff,4,0,2);
                    ImGui.SetTooltip($"{group}   {p.Cell}   {p.Path.Split('/').Last()}");
                }
            }
            if(locked.Contains(p.Id))
            {
                draw.AddRect(a,b,0xff49dafa,4,0,2);
                draw.AddCircleFilled(b-new Vector2(5),3,0xff49dafa);
            }
        }
        void Outline(Piece p,uint color)=>draw.AddRect(Pos(p.X,p.Y),Pos(p.X+p.W,p.Y+p.H)-new Vector2(2),color,4,0,3);
        if(from!=null)Outline(from,0xff40beff);
        if(to!=null)Outline(to,0xff8df774);
        if(title=="Current" && next?.ReturnTo is {} landing)
        {
            var center=Pos(landing.X,landing.Y)+new Vector2(7,7);
            draw.AddCircleFilled(center,5,0xffffc48b);
        }
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(20+size*width,20+size*height));
    }
}

