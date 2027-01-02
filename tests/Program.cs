using Poe2Inventory;
var rng=new Random(45);
void Check(List<Piece> bag,int width,int height,HashSet<long> locks,string priority="",bool columns=false)
{
    var goal=Planner.Pack(bag,width,height,locks,priority,columns)??throw new Exception("Layout");
    var route=Planner.Route(bag,goal,width,height)??throw new Exception("Route");
    var fixedItems=bag.Where(i=>locks.Contains(i.Id)).ToList();
    Piece? held=null;
    foreach(var step in route)
    {
        if(step.Tile==null || locks.Contains(step.Tile.Id) || (held!=null && held.Id!=step.Tile.Id))
            throw new Exception("Invalid click");
        held=step.HeldAfter;
        if(step.After.Count+(held==null?0:1)!=bag.Count || !fixedItems.All(step.After.Contains) ||
            step.After.Any(p=>p.X<0||p.Y<0||p.X+p.W>width||p.Y+p.H>height) ||
            Planner.Cells(step.After,width,height).Count(p=>p!=null)!=step.After.Sum(p=>p.W*p.H))
            throw new Exception("Invalid board");
    }
    if(held!=null || !goal.All((route.LastOrDefault()?.After??bag).Contains))throw new Exception("Incomplete");
}
for(int test=0;test<300;test++)
{
    List<Piece> bag=[];
    string[] groups=["Currency","Gems","Rings","Weapons","Armours/Gloves"];
    for(int i=1;i<=18;i++)
    {
        int k=rng.Next(groups.Length);
        var p=new Piece(i,"Metadata/Items/"+groups[k]+"/Test",0,0,k>=3?2:1,k==3?4:k==4?2:1);
        var slots=Planner.Spots(p,12,5).Where(s=>!bag.Any(s.Hits)).ToList();
        if(slots.Count>0)bag.Add(slots[rng.Next(slots.Count)]);
    }
    Check(bag,12,5,test%2==0?[1]:[]);
}
Console.WriteLine("300 inventory layouts passed");
List<Piece> sample=[new(1,"Metadata/Items/Weapons/A",0,0,2,3),new(2,"Metadata/Items/Gems/B",4,1,1,1),
    new(3,"Metadata/Items/Gems/C",4,2,1,1),new(4,"Metadata/Items/Rings/D",7,2,1,1)];
foreach(bool columns in new[]{true,false})
{
    var goal=Planner.Pack(sample,12,5,[4],"Gems",columns)!;
    if(goal.Single(i=>i.Id==2).Cell!="A1" || goal.Single(i=>i.Id==3).Cell!=(columns?"A2":"B1")
        || goal.Single(i=>i.Id==4).Cell!="H3")throw new Exception("Group priority or lock failed");
}
List<Piece> full=[new(1,"Metadata/Items/Rings/A",0,0,1,1),new(2,"Metadata/Items/Gems/B",1,0,1,1)];
var swap=Planner.Next(full,Planner.Pack(full,2,1,[])!,2,1);
if(swap?.ReturnTo?.Cell!="B1" || swap?.To.Cell!="A1")throw new Exception("Full bag swap");
for(int n=0;n<30;n++)
{
    var slots=Enumerable.Range(0,144).OrderBy(_=>rng.Next()).ToArray();
    var tab=slots.Take(100).Select((cell,i)=>new Piece(i+1,
        $"Metadata/Items/{(i%2==0?"Gems":"Currency")}/Base{i}", cell%12,cell/12,1,1)).ToList();
    Check(tab,12,12,[1,3],"Gems");
}
Console.WriteLine("30 stash layouts passed");
if(!Planner.IsStash(24,24)||Planner.IsStash(107,12)||Planner.IsStash(37,10))throw new Exception("Tab type");
foreach(int count in new[]{40,400,575,576})
{
    var quad=Enumerable.Range(0,count).Select(i=>new Piece(i+1,$"Metadata/Items/Gems/{count-i:D3}",i%24,i/24,1,1)).ToList();
    Check(quad,24,24,[1]);
}
for(int round=0;round<10;round++)
{
    List<Piece> mixed=[];
    for(int i=0;i<90;i++)
    {
        int w=i%4==0?2:1,h=w==2?3:1;
        var piece=new Piece(i+1,w==2?"Metadata/Items/Weapons/A":"Metadata/Items/Rings/B",0,0,w,h);
        var options=Planner.Spots(piece,24,24).Where(s=>!mixed.Any(s.Hits)).ToArray();
        mixed.Add(options[rng.Next(options.Length)]);
    }
    Check(mixed,24,24,[1,5],"Rings",round%2==0);
}
Console.WriteLine("14 quad layouts passed");
foreach(var mode in new[]{LayoutMode.Rows,LayoutMode.Columns,LayoutMode.Split})
foreach(bool right in new[]{true,false})
foreach(bool bottom in new[]{true,false})
foreach(bool vertical in new[]{true,false})
{
    var layout=Planner.ByType(sample,12,5,[4],"Gems",mode,right,bottom,vertical)!;
    var gem=layout.Single(i=>i.Id==2);
    var weapon=layout.Single(i=>i.Id==1);
    if(gem.X!=(right?11:0)||gem.Y!=(bottom?4:0)||!layout.Contains(sample[3]))throw new Exception("Corner or lock");
    if(mode==LayoutMode.Rows && gem.Y>=weapon.Y && gem.Y<weapon.Y+weapon.H)throw new Exception("Rows");
    if(mode==LayoutMode.Columns && gem.X>=weapon.X && gem.X<weapon.X+weapon.W)throw new Exception("Columns");
    if(mode==LayoutMode.Split && (vertical?weapon.X!=(right?0:10):weapon.Y!=(bottom?0:2)))throw new Exception("Split");
    if(Planner.Route(sample,layout,12,5)==null)throw new Exception("No route");
}
if(Planner.ByType(full,2,1,[],"",LayoutMode.Rows,false,false,false)!=null)throw new Exception("No space");
Console.WriteLine("24 corner, edge and lock combinations plus no-space case passed");

List<Piece> merchant =
[
    new(1,"Metadata/Items/Rings/A",0,0,1,1),
    new(2,"Metadata/Items/Rings/B",1,0,1,1),
    new(3,"Metadata/Items/Belts/A",2,0,2,1),
    new(4,"Metadata/Items/Rings/C",4,0,1,1)
];
List<Piece> merchantTarget =
[
    merchant[0] with { X=1 }, merchant[1] with { X=0 },
    merchant[2] with { X=4 }, merchant[3] with { X=6 }
];
var directRoute=Planner.Route(merchant,merchantTarget,12,12,directOnly:true)!;
if(directRoute.Count!=4 ||
    !directRoute.Select(step=>step.Tile!.Id).SequenceEqual(new long[]{4,4,3,3}) ||
    !merchant.Take(2).All(directRoute[^1].After.Contains) ||
    !merchantTarget.Skip(2).All(directRoute[^1].After.Contains))
    throw new Exception("Merchant sort must leave blocked listings and only move each reachable listing once.");
Console.WriteLine("Merchant direct moves and blocked swap passed");
