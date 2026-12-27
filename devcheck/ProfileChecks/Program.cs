using System;
using ZayedLaser.Geometry;

class Program
{
    static void Check(bool ok) { if(!ok) throw new Exception("Assertion failed"); }
    static void Reject(Func<ProfilePlan> action)
    {
        try { action(); } catch(ArgumentException) { return; }
        throw new Exception("Invalid input accepted");
    }
    static void Main(string[] args)
    {
        foreach(var pattern in HingePatternTable.All)
        {
            ProfilePlan Make(bool reverse=false, int sign=1, double x=115, double length=15*Math.PI/2,
                double width=60, double offset=0, double y=95) =>
                ProfilePlan.Create(new Vec2(x,sign*y),new Vec2(115,sign*15),new Vec2(100+offset,0),
                    new Vec2(0,0), new Vec2(100,0),new Vec2(115,sign*15),new Vec2(100,sign*15),
                    length,width,3,.15,pattern,reverse);
            foreach(int sign in new[]{1,-1})
            foreach(bool reverse in new[]{true,false})
            {
                var p=Make(reverse,sign);
                Check(Math.Abs(p.Length-205.9181393921158)<1e-8);
                Check(p.Start==(reverse?80:100) && Math.Abs(p.AngleRad-sign*(reverse?-1:1)*Math.PI/2)<1e-9);
                var drawing=DxfExport.Build(p.Export());
                Check(drawing.Entities.Count==p.Field.Paths.Count+1 && drawing.Entities[0].Value.IsClosed);
                for(int i=1;i<drawing.Entities.Count;i++)
                    foreach(var pt in drawing.Entities[i].Value.Points)
                        Check(pt.X>=p.Start+.075 && pt.X<=p.End-.075 && pt.Y>=.075 && pt.Y<=59.925);
            }
            Reject(()=>Make(x:110)); Reject(()=>Make(y:-65)); Reject(()=>Make(width:double.NaN));
            Reject(()=>Make(offset:.1)); Reject(()=>Make(length:45*Math.PI/2)); Reject(()=>Make(width:1));
            foreach(double degrees in new[]{45.0, 120, 150})
            {
                double theta=degrees*Math.PI/180;
                var center=new Vec2(100,40);
                var radial=new Vec2(Math.Sin(theta),-Math.Cos(theta));
                var end=center+radial*40;
                var p=ProfilePlan.Create(new Vec2(0,0),new Vec2(100,0),end,end+radial.Perp*80,
                    new Vec2(100,0),end,center,theta*40,60,3,.15,pattern);
                Check(Math.Abs(p.Length-(180+theta*41.5))<1e-8);
            }
            var plan=Make();
            Console.WriteLine($"PASS {pattern.Id} {plan.Field.Paths.Count} paths, {plan.Field.Warnings.Count} warnings");
            if(args.Length>0 && pattern.Id=="straight") DxfExport.Save(args[0],plan.Export());
        }
    }
}
