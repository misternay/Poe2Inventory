namespace Poe2Inventory;

public record Piece(long Id,string Path,int X,int Y,int W,int H)
{
    private static readonly HashSet<string> ItemGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        "Currency", "Gems", "SkillGems", "SupportGems", "Jewels", "Maps", "Waystones", "Flasks", "Charms",
        "Rings", "Amulets", "Belts", "Quivers", "Weapons", "Helmets", "Boots", "Gloves", "BodyArmours",
        "Shields", "Armours", "Runes", "Essences", "Fragments", "QuestItems"
    };

    public string Group => Classify(Path);
    public static string Classify(string path)
    {
        var parts=path.Split('/');
        foreach(var part in parts.Skip(2))
        {
            if(part=="Armours")continue;
            if(ItemGroups.Contains(part))
                return part switch {"SkillGems" or "SupportGems"=>"Gems","Maps"=>"Waystones",_=>part};
        }
        return parts.Length>3?parts[2]:"Other";
    }
    public bool Hits(Piece b)=>X<b.X+b.W && X+W>b.X && Y<b.Y+b.H && Y+H>b.Y;
    public bool Same(Piece b)=>X==b.X && Y==b.Y;
    public string Cell=>$"{(char)('A'+X)}{Y+1}";
}
public record struct Move(Piece From,Piece To,bool Buffer=false,Piece? ReturnTo=null);

public record ActionStep(Piece? Tile,Piece? HeldAfter,List<Piece> After);
public enum LayoutMode { Compact, Rows, Columns, Split }
public static class Planner
{
    public static bool IsStash(int w,int h)=>w==h && w is 12 or 24;
    public static Piece?[] Cells(IEnumerable<Piece> items,int width,int height)
    {
        var cells=new Piece?[width*height];
        foreach(var item in items)
            for(int y=item.Y;y<item.Y+item.H;y++)
                for(int x=item.X;x<item.X+item.W;x++)
                    cells[y*width+x]=item;
        return cells;
    }
    public static IEnumerable<Piece> Spots(Piece item,int width,int height)
    {
        for(int y=0;y<=height-item.H;y++)
            for(int x=0;x<=width-item.W;x++)
                yield return item with {X=x,Y=y};
    }
    public static List<Piece>? Pack(List<Piece> items,int width,int height,HashSet<long> locked,string priority="",bool columns=false,Action<bool>? reportCompact=null)
    {
        List<Piece>? first=null;
        foreach(var fixedSet in new[]{locked,locked.Concat(items.Where(i=>i.W*i.H>1).Select(i=>i.Id)).ToHashSet()})
        {
            foreach(var order in new[]{priority,""}.Distinct())
            foreach(bool direction in new[]{columns,!columns})
            {
                var target=Arrange(items,width,height,fixedSet,order,direction);
                if(target==null)continue;
                first??=target;
                if(Route(items,target,width,height)!=null)
                {
                    reportCompact?.Invoke(fixedSet!=locked);
                    return target;
                }
            }
        }
        return first;
    }

    public static List<Piece>? ByType(List<Piece> items,int width,int height,HashSet<long> locked,
        string priority,LayoutMode mode,bool right,bool bottom,bool vertical)
    {
        bool columns=mode==LayoutMode.Columns || (mode==LayoutMode.Split && vertical);
        var result=items.Where(p=>locked.Contains(p.Id)).ToList();
        var occupied=Cells(result,width,height);
        int lane=0;
        bool far=false;
        var groups=items.Where(p=>!locked.Contains(p.Id)).GroupBy(p=>p.Group)
            .OrderByDescending(g=>g.Key==priority).ThenByDescending(g=>g.Sum(i=>i.W*i.H))
            .ThenBy(g=>g.Key,StringComparer.Ordinal);
        foreach(var group in groups)
        {
            int end=lane;
            foreach(var item in group.OrderByDescending(p=>p.W*p.H).ThenBy(p=>p.Path,StringComparer.Ordinal).ThenBy(p=>p.Id))
            {
                int across=columns?height-item.H:width-item.W;
                int depth=columns?width-item.W:height-item.H;
                Piece? spot=null;
                for(int d=lane;d<=depth && spot==null;d++)
                for(int j=0;j<=across;j++)
                {
                    int x=columns?d:j, y=columns?j:d;
                    if(right ^ (far && columns))x=width-item.W-x;
                    if(bottom ^ (far && !columns))y=height-item.H-y;
                    bool free=true;
                    for(int yy=y;yy<y+item.H && free;yy++)
                        for(int xx=x;xx<x+item.W;xx++)
                            if(occupied[yy*width+xx]!=null){free=false;break;}
                    if(!free)continue;
                    spot=item with {X=x,Y=y};
                    end=Math.Max(end,d+(columns?item.W:item.H));
                    break;
                }
                if(spot==null)return null;
                result.Add(spot);
                for(int y=spot.Y;y<spot.Y+spot.H;y++)
                    for(int x=spot.X;x<spot.X+spot.W;x++)occupied[y*width+x]=spot;
            }
            if(mode==LayoutMode.Split)far=!far;
            else lane=end;
        }
        return result;
    }

    // Merchant listings relock after placement, so a direct route returns only the reachable prefix.
    public static List<ActionStep>? Route(List<Piece> items,List<Piece> plan,int width,int height,bool directOnly=false)
    {
        var board=items.ToList();
        var steps=new List<ActionStep>();
        for(int i=0;i<Math.Max(180,items.Count*3);i++)
        {
            var m=Planner.Next(board,plan,width,height,directOnly);
            if(m==null)break;
            var move=m.Value;
            board.Remove(move.From);
            steps.Add(new(move.From,move.From,board.ToList()));
            Piece? displaced=null;
            if(move.ReturnTo is {} back)
            {
                displaced=board.Single(p=>p.Id==back.Id);
                board.Remove(displaced);
            }
            board.Add(move.To);
            steps.Add(new(move.To,displaced,board.ToList()));
            if(move.ReturnTo is {} landing)
            {
                board.Add(landing);
                steps.Add(new(landing,null,board.ToList()));
            }
        }
        return directOnly || plan.All(board.Contains)?steps:null;
    }

    private static List<Piece>? Arrange(List<Piece> items,int width,int height,HashSet<long> locked,string priority,bool columns)
    {
        var result=items.Where(i=>locked.Contains(i.Id)).ToList();
        var occupied=Cells(result,width,height);
        var groups=items.Where(i=>!locked.Contains(i.Id)).GroupBy(i=>i.Group)
            .OrderByDescending(g=>g.Key==priority).ThenByDescending(g=>g.Max(i=>i.W*i.H)).ThenBy(g=>g.Key,StringComparer.Ordinal);
        foreach(var group in groups)
        {
            foreach(var item in group.OrderByDescending(i=>i.W*i.H).ThenBy(i=>i.Path,StringComparer.Ordinal).ThenBy(i=>i.Id))
            {
                if(item.W==1 && item.H==1)
                {
                    int slot=0;
                    while(slot<occupied.Length)
                    {
                        int index=columns?(slot%height)*width+slot/height:slot;
                        if(occupied[index]==null)
                        {
                            var placed=item with {X=index%width,Y=index/width};
                            occupied[index]=placed;
                            result.Add(placed);
                            break;
                        }
                        slot++;
                    }
                    if(slot==occupied.Length)return null;
                    continue;
                }
                var candidates=Spots(item,width,height);
                if(columns)candidates=candidates.OrderBy(p=>p.X).ThenBy(p=>p.Y);
                var target=candidates.FirstOrDefault(p=>!result.Any(p.Hits));
                if(target==null)return null;
                result.Add(target);
                for(int y=target.Y;y<target.Y+target.H;y++)
                    for(int x=target.X;x<target.X+target.W;x++)occupied[y*width+x]=target;
            }
        }
        return result;
    }
    public static Move? Next(List<Piece> items,List<Piece> plan,int width,int height,bool directOnly=false)
    {
        var cells=Cells(items,width,height);
        bool Free(Piece p)
        {
            for(int y=p.Y;y<p.Y+p.H;y++)
                for(int x=p.X;x<p.X+p.W;x++)
                    if(cells[y*width+x] is {} other && other.Id!=p.Id)return false;
            return true;
        }
        var byId=items.ToDictionary(i=>i.Id);
        var moves=plan.Select(to=>(From:byId[to.Id],To:to)).Where(m=>!m.From.Same(m.To)).ToList();
        foreach(var m in moves)
            if(Free(m.To))return new Move(m.From,m.To);
        if(directOnly || moves.Count==0)return null;
        if(moves.All(m=>m.From.W==1 && m.From.H==1))
        {
            int empty=Array.IndexOf(cells,null);
            if(empty>=0)
            {
                var item=moves[0].From;
                return new Move(item,item with {X=empty%width,Y=empty/width},true);
            }
            foreach(var move in moves)
            {
                var other=cells[move.To.Y*width+move.To.X]!;
                if(other.Path!=move.From.Path)
                    return new Move(move.From,move.To,ReturnTo:other with {X=move.From.X,Y=move.From.Y});
            }
            return null;
        }
        // Clear one destination at a time, including cases with multiple blockers.
        int CountBlockers(Piece goal)=>moves.Count(b=>b.From.Id!=goal.Id && b.From.Hits(goal));
        int best=moves.Count==0?0:moves.Min(m=>CountBlockers(m.To));
        foreach(var goal in moves.Where(m=>CountBlockers(m.To)==best))
        {
            var blockers=moves.Where(m=>m.From.Id!=goal.From.Id && m.From.Hits(goal.To)).ToList();
            foreach(var blocker in blockers.OrderByDescending(m=>m.From.W*m.From.H))
            {
                var space=Spots(blocker.From,width,height)
                    .Where(p=>!p.Hits(goal.To) && Free(p))
                    .OrderBy(p=>plan.Count(p.Hits)).FirstOrDefault();
                if(space!=null)return new Move(blocker.From,space,true);
            }

        }
        // A swap finishes one target. The displaced item must have a known free landing spot.
        foreach(var move in moves)
        {
            var blockers=items.Where(i=>i.Id!=move.From.Id && move.To.Hits(i)).ToArray();
            if(blockers.Length!=1)continue;
            var displaced=blockers[0];
            if(displaced.Path==move.From.Path)continue;
            bool Fits(Piece p)=>!p.Hits(move.To) &&
                !items.Any(i=>i.Id!=move.From.Id && i.Id!=displaced.Id && p.Hits(i));
            var target=plan.Single(i=>i.Id==displaced.Id);
            var origin=displaced with {X=move.From.X,Y=move.From.Y};
            var landing=Fits(target)?target:
                origin.X+origin.W<=width && origin.Y+origin.H<=height && Fits(origin)?origin:
                Spots(displaced,width,height).FirstOrDefault(Fits);
            if(landing!=null)return new Move(move.From,move.To,ReturnTo:landing);
        }
        return null;
    }
}
