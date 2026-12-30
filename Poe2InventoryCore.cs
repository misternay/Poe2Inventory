using GameHelper;
using GameHelper.Plugin;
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
    private nint activeList;
    private readonly HashSet<long> bagLocks=[];
    private readonly HashSet<long> tabLocks=[];
    private HashSet<long> locked=>stash?tabLocks:bagLocks;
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
        remaining = 0;
        if (plan != null)
        {
            var current = items.Select(p => (p.Id, p.X, p.Y)).ToHashSet();
            remaining = plan.Count(p => !current.Contains((p.Id, p.X, p.Y)));
        }
    }
    private long refresh;
    private List<Piece> items=[];
    private List<Piece>? plan;

    private int width,height;
    private ScanResult scan = new("Waiting for character");
    private string previous="";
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

}

