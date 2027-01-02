using System.Numerics;
using ImGuiNET;
namespace Poe2Inventory;
public sealed partial class Poe2InventoryCore
{
    static readonly Vector4 Mint=new(.46f,.94f,.77f,1), Amber=new(1,.78f,.39f,1), Muted=new(.72f,.78f,.84f,1);
    static readonly Vector4 Selected=new(.075f,.37f,.32f,1);
    static readonly uint[] Palette=[0xff765134,0xff656623,0xff544789,0xff366e79,0xff846345,0xff62466a];
    static void PushTheme(float inset)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(inset));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize,0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding,5+inset);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding,5f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding,new Vector2(9,6));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(6,7));
        ImGui.PushStyleColor(ImGuiCol.WindowBg,new Vector4(.066f,.087f,.114f,.98f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive,new Vector4(.1f,.18f,.21f,1));
        ImGui.PushStyleColor(ImGuiCol.Text,new Vector4(.95f,.97f,1,1));
        ImGui.PushStyleColor(ImGuiCol.FrameBg,new Vector4(.16f,.21f,.26f,1));
        ImGui.PushStyleColor(ImGuiCol.Button,new Vector4(.15f,.21f,.27f,1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered,new Vector4(.2f,.4f,.43f,1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,new Vector4(.1f,.29f,.31f,1));
        ImGui.PushStyleColor(ImGuiCol.CheckMark,Mint);
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram,Selected);
    }
    static void PopTheme()
    {
        ImGui.PopStyleColor(9);
        ImGui.PopStyleVar(6);
    }
    static bool Choice(string label,bool selected,float width)
    {
        if(selected)ImGui.PushStyleColor(ImGuiCol.Button,Selected);
        bool pressed=ImGui.Button(label,new Vector2(width,0));
        if(selected)ImGui.PopStyleColor();
        return pressed;
    }
    private string ContainerName=>!stash?"Inventory":width==24?"Quad stash":"Stash";
    private void DragHandle(Vector2 position,Vector2 origin,Vector2 limit)
    {
        ref Vector2 offset=ref (width==24?ref quadOffset:ref stashOffset);
        var start=ImGui.GetCursorScreenPos();
        float height=ImGui.GetFrameHeight();
        ImGui.InvisibleButton($"##dragStash{width}",new Vector2(24,height));
        bool active=ImGui.IsItemActive();
        bool hovered=ImGui.IsItemHovered();
        if(active || hovered)ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        if(hovered && !active)ImGui.SetTooltip("Drag to move  /  Right-click to reset");
        if(active && ImGui.IsMouseDragging(ImGuiMouseButton.Left,0))
        {
            var moved=Vector2.Clamp(position+ImGui.GetIO().MouseDelta,new Vector2(4),limit);
            offset=moved-origin;
        }
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            offset=Vector2.Zero;
            SaveSettings();
        }
        else if(ImGui.IsItemDeactivated())SaveSettings();
        var color=ImGui.ColorConvertFloat4ToU32(active||hovered?Mint:Muted);
        var center=start+new Vector2(12,height/2);
        for(int row=-1;row<=1;row++)
            for(int col=-1;col<=1;col+=2)
                ImGui.GetWindowDrawList().AddCircleFilled(center+new Vector2(col*3,row*6),1.5f,color);
    }
    private List<Piece>? merchantPlanToConfirm;
    private bool merchantWarningVisible;

    private void RequestSort(bool confirmedMerchant)
    {
        merchantSortConfirmed=confirmedMerchant;
        requestedAt=Environment.TickCount64;
        focusAttempt=0;
        message="Returning focus to PoE2...";
        RestoreGame(requestedAt);
    }

    private void DrawMerchantSortConfirmation()
    {
        if(!ImGui.BeginPopup("##MerchantSortConfirmation"))return;
        try
        {
            if(!merchantTab || !scan.Ready || plan==null || plan!=merchantPlanToConfirm || remaining==0)
            {
                ImGui.CloseCurrentPopup();
                return;
            }
            merchantWarningVisible=true;
            ImGui.TextUnformatted("Sort Merchant's Tab?");
            ImGui.TextUnformatted(remaining==1?"1 listing will move.":$"{remaining} listings will move.");
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX()+ImGui.GetFontSize()*26);
            ImGui.TextWrapped("Moving listed items restarts their trade lock. You won't be able to change their prices or remove them until the lock expires.");
            ImGui.PopTextWrapPos();
            if(ImGui.Button("Cancel"))ImGui.CloseCurrentPopup();
            ImGui.SameLine();
            if(ImGui.Button("Sort anyway"))
            {
                ImGui.CloseCurrentPopup();
                RequestSort(true);
            }
        }
        finally{ImGui.EndPopup();}
    }

    private void Toolbar(Vector2 anchor,bool busy)
    {
        PushTheme(5);
        var screen=ImGui.GetIO().DisplaySize;
        float barWidth=Math.Max(184,ImGui.CalcTextSize("Sort stash    Hide plan").X+70);
        float modeWidth=Math.Max(82,ImGui.CalcTextSize("Split Columns").X+22);
        barWidth+=modeWidth+6;
        float controlsWidth=barWidth;
        if(stash)barWidth+=30;
        var origin=new Vector2(stash?anchor.X:anchor.X-barWidth,anchor.Y-ImGui.GetFrameHeight()-10-(stash?16:0));
        var limit=Vector2.Max(new Vector2(4),screen-new Vector2(barWidth+4,ImGui.GetFrameHeight()+14));
        var offset=stash?(width==24?quadOffset:stashOffset):Vector2.Zero;
        var position=Vector2.Clamp(origin+offset,new Vector2(4),limit);
        float x=position.X,y=position.Y;
        ImGui.SetNextWindowPos(new Vector2(x,y),ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(barWidth,0));
        var flags=ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|
            ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoFocusOnAppearing;
        if(busy)flags|=ImGuiWindowFlags.NoInputs;
        bool draw=ImGui.Begin("##InventorySortActions",flags);
        try
        {
            if(!draw)return;
            if(busy)
            {
                int total=clicks+actions.Count;
                bool waiting=requestedAt!=0;
                ImGui.ProgressBar(waiting?0:clicks/(float)Math.Max(total,1),new Vector2(-1,ImGui.GetFrameHeight()),
                    waiting?"Preparing...":$"Sorting {clicks}/{total}   Esc");
                return;
            }
            if(stash && buttonAnchor==null)
            {
                ImGui.TextColored(Muted,items.Count==0?"Stash empty":"Checking stash grid");
                return;
            }
            float primary=(controlsWidth-modeWidth-22)*.55f;
            if(!stash)
            {
                if(Choice(ModeLabel,false,modeWidth))show=true;
                ImGui.SameLine();
            }
            if(!stash)
            {
                if(Choice(show?"Hide plan":"Plan",show,controlsWidth-modeWidth-22-primary))show=!show;
                ImGui.SameLine();
            }
            ImGui.BeginDisabled(plan==null || items.Count==0 || remaining==0);
            bool pressed=Choice(merchantTab?"Sort shop":stash?(width==24?"Sort quad":"Sort stash"):"Sort",true,primary);
            ImGui.EndDisabled();
            if(pressed)
            {
                if(merchantTab)
                {
                    merchantPlanToConfirm=plan;
                    ImGui.OpenPopup("##MerchantSortConfirmation");
                }
                else RequestSort(false);
            }
            DrawMerchantSortConfirmation();
            if(stash)
            {
                ImGui.SameLine();
                if(Choice(show?"Hide plan":"Plan",show,controlsWidth-modeWidth-22-primary))show=!show;
                ImGui.SameLine();
                if(Choice(ModeLabel,false,modeWidth))show=true;
                ImGui.SameLine();
                DragHandle(position,origin,limit);
            }
        }
        finally{ImGui.End();PopTheme();}
        string note=plan==null && items.Count>0?"No room. Choose another layout.":message;
        if(note=="" && plan!=null && remaining==0)
            note=merchantBlocked>0?"No direct moves. Try another layout.":items.Count==0?"Empty":"Grouped";
        if(note=="" || requestedAt!=0)return;
        var size=ImGui.CalcTextSize(note)+new Vector2(18,10);
        var pos=new Vector2(Math.Clamp(stash?x:x+barWidth-size.X,4,Math.Max(4,screen.X-size.X-4)),y>=size.Y+5?y-size.Y-3:y+ImGui.GetFrameHeight()+13);
        var list=ImGui.GetForegroundDrawList();
        list.AddRectFilled(pos,pos+size,0xfa1e1711,5);
        list.AddText(pos+new Vector2(9,5),ImGui.ColorConvertFloat4ToU32(note is "Sort complete" or "Grouped"?Mint:Amber),note);
    }
}
