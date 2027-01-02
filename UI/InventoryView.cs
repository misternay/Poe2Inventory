using System.Numerics;
using ImGuiNET;

namespace Poe2Inventory;

public sealed partial class Poe2InventoryCore
{
    private int CellSize=>height==24?Math.Clamp((int)(ImGui.GetIO().DisplaySize.Y-310)/24,14,25):31;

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
        string container=merchantTab && scan.Ready?"Merchant's Tab":ContainerName;
        bool draw=ImGui.Begin(container+"   /   Group by type###Poe2Inventory",ref show,ImGuiWindowFlags.AlwaysAutoResize);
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
            if(merchantBlocked>0)
                ImGui.TextWrapped($"{merchantBlocked} listings cannot reach this layout in one move and will stay in place.");
            var move=next;
            if(move is {} step)
            {
                ImGui.TextColored(new(1,.78f,.32f,1),$"{step.From.Group}   {step.From.Cell}");
                ImGui.SameLine();
                ImGui.TextColored(new(.45f,.94f,.62f,1),$"->   {step.To.Cell}"+(step.Buffer?"  (temporary)":""));
            }
            else ImGui.TextUnformatted(merchantBlocked>0?"No direct moves for this layout.":remaining==0?"Grouped":"Make space for the next move.");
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
