using System.Numerics;
using System.Text.Json;
using ImGuiNET;

namespace Poe2Inventory;

public sealed partial class Poe2InventoryCore
{
    private LayoutMode mode;
    private bool rightEdge,bottomEdge,saveFailed;
    private record LayoutOptions(LayoutMode Mode,bool Right,bool Bottom,bool Vertical,string Priority,
        float StashX=0,float StashY=0,float QuadX=0,float QuadY=0);
    private Vector2 stashOffset,quadOffset;
    private string LayoutPath=>Path.Combine(DllDirectory,"config","layout.json");
    private void LoadLayout()
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(DllDirectory,"config"));
            var legacy=Path.Combine(DllDirectory,"layout.json");
            if(!File.Exists(LayoutPath) && File.Exists(legacy)) File.Copy(legacy,LayoutPath);
            if(!File.Exists(LayoutPath))return;
            var options=JsonSerializer.Deserialize<LayoutOptions>(File.ReadAllText(LayoutPath));
            if(options==null || !Enum.IsDefined(options.Mode))return;
            stashOffset=new(options.StashX,options.StashY);
            quadOffset=new(options.QuadX,options.QuadY);
            mode=options.Mode;
            rightEdge=options.Right;
            bottomEdge=options.Bottom;
            columns=options.Vertical;
            priority=options.Priority??"";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){saveFailed=true;}
    }
    public override void SaveSettings()
    {
        try
        {
            var options=new LayoutOptions(mode,rightEdge,bottomEdge,columns,priority,stashOffset.X,stashOffset.Y,quadOffset.X,quadOffset.Y);
            Directory.CreateDirectory(Path.Combine(DllDirectory,"config"));
            File.WriteAllText(LayoutPath+".tmp",JsonSerializer.Serialize(options));
            File.Move(LayoutPath+".tmp",LayoutPath,true);
            saveFailed=false;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){saveFailed=true;}
    }
    private static uint GroupColor(string group)=>group switch
    {
        "Currency"=>0xff285e78, "Gems"=>0xff635522, "Weapons"=>0xff40428a,
        "Jewels"=>0xff835062, "Rings"=>0xff8b5b43, "Waystones"=>0xff566a44,
        _=>Palette[group.Sum(c=>(int)c)%Palette.Length]
    };
    private string ModeLabel=>mode==LayoutMode.Split?(columns?"Split Columns":"Split Rows"):mode.ToString();
    private static readonly (LayoutMode Mode,bool Vertical,string Label)[] Cards=
    [
        (LayoutMode.Compact,false,"Compact"),
        (LayoutMode.Rows,false,"Rows"),
        (LayoutMode.Columns,false,"Columns"),
        (LayoutMode.Split,false,"Split Rows"),
        (LayoutMode.Split,true,"Split Columns")
    ];
    private void DrawLayoutOptions()
    {
        float span=ImGui.GetContentRegionAvail().X;

        bool changed=false;
        foreach(var (option,vertical,label) in Cards)
        {
            bool split=option==LayoutMode.Split;
            float card=split?(span-6)/2:(span-12)/3;
            if(option!=LayoutMode.Compact && (!split || vertical))ImGui.SameLine();
            var a=ImGui.GetCursorScreenPos();
            float h=ImGui.GetTextLineHeight()+44;
            bool selected=mode==option && (!split || columns==vertical);
            if(ImGui.InvisibleButton("##layout"+label,new Vector2(card,h)))
            {
                mode=option;
                if(split)columns=vertical;
                changed=true;
                selected=true;
            }
            var draw=ImGui.GetWindowDrawList();
            var b=a+new Vector2(card,h);
            uint fill=ImGui.IsItemActive()?0xff3b4940:ImGui.IsItemHovered()?0xff504436:selected?0xff393c19:0xff29221b;
            draw.AddRectFilled(a,b,fill,7);
            if(selected)draw.AddRect(a,b,0xffbcdf74,7,0,1.5f);
            for(int y=0;y<3;y++)
            for(int x=0;x<5;x++)
            {
                int band=option switch
                {
                    LayoutMode.Rows=>x<=4-y?y:-1,
                    LayoutMode.Columns=>y<=2-x%2 && x<4?x/2:-1,
                    LayoutMode.Split when vertical=>x==2?-1:x<2?0:2,
                    LayoutMode.Split=>y==1?-1:y,
                    _=>y*5+x<12?(y*5+x)/4:-1
                };
                var cell=a+new Vector2(card/2-24+x*10,8+y*8);
                uint color=band switch {0=>0xffb6dc73,1=>0xff70bcf3,2=>0xffebaa82,_=>0xff483e34};
                draw.AddRectFilled(cell,cell+new Vector2(8,6),color,1.5f);
            }

            draw.AddText(a+new Vector2((card-ImGui.CalcTextSize(label).X)/2,36),selected?0xffb6ec84:0xffede4dc,label);
        }
        ImGui.TextColored(Muted,mode switch
        {
            LayoutMode.Rows=>"Start each type on a new row.",
            LayoutMode.Columns=>"Start each type in a new column.",
            LayoutMode.Split when columns=>"Fill columns from the left and right edges.",
            LayoutMode.Split=>"Fill rows from the top and bottom edges.",
            _=>"Fill gaps and keep matching items together."
        });
        ImGui.SetNextItemWidth((span-6)*.5f);
        if(ImGui.BeginCombo("##priority",priority==""?"Largest first":priority+" first"))
        {
            if(ImGui.Selectable("Largest first",priority=="")){priority="";changed=true;}
            foreach(var name in items.Select(i=>i.Group).Distinct().Order())
                if(ImGui.Selectable(name+" first",priority==name)){priority=name;changed=true;}
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if(mode!=LayoutMode.Compact)
        {
            string[] corners=["Top left","Top right","Bottom left","Bottom right"];
            int index=(rightEdge?1:0)+(bottomEdge?2:0);
            ImGui.SetNextItemWidth(-1);
            if(ImGui.Combo("##corner",ref index,corners,corners.Length))
            {
                rightEdge=(index&1)!=0;
                bottomEdge=index>=2;
                changed=true;
            }

        }
        else changed|=ImGui.Checkbox("Fill columns first",ref columns);
        if(changed)
        {
            message="";
            Replan();
            showTarget=plan!=null;
            SaveSettings();
        }
        if(saveFailed)ImGui.TextColored(Amber,"Could not save layout settings");
        ImGui.Separator();
    }
}
