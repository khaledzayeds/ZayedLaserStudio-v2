using System;

namespace ZayedLaser.Geometry
{
    // Sketch coordinates in mm. Arc start defines the first leg, regardless of line order.
    public sealed class ProfilePlan
    {
        public double Radius { get; private set; }
        public double AngleRad { get; private set; }
        public double Start { get; private set; }
        public double End { get; private set; }
        public double Length { get; private set; }
        public HingeField Field { get; private set; }
        public double Width => Field.Spec.HeightMm;
        const double Tol = 0.001;

        static void Require(bool valid, string error)
        {
            if (!valid) throw new ArgumentException(error);
        }

        static Vec2 Leg(Vec2 joint, Vec2 a, Vec2 b)
        {
            bool first = (a-joint).Length <= Tol;
            Require(first != ((b-joint).Length <= Tol), "Connect one straight line to each arc end.");
            return (first ? b : a) - joint;
        }

        static double Cross(Vec2 a, Vec2 b) => a.X*b.Y - a.Y*b.X;
        static double Dot(Vec2 a, Vec2 b) => a.X*b.X + a.Y*b.Y;

        public static ProfilePlan Create(Vec2 a, Vec2 b, Vec2 c, Vec2 d,
            Vec2 start, Vec2 end, Vec2 center, double arcLength,
            double width, double thickness, double kerf, HingePattern pattern, bool reverse = false)
        {
            Require(width >= 1 && width <= 3000 && thickness >= .5 && thickness <= 25 &&
                    kerf >= 0 && kerf <= 2 && kerf < thickness, "Check width, thickness and kerf (mm).");
            if (reverse) { var tmp = start; start = end; end = tmp; }
            Vec2 u = start-center, v = end-center;
            double r = u.Length;
            Require(r > Tol && r <= 3000 && Math.Abs(v.Length-r) <= Tol && (end-start).Length > 2*Tol,
                "Use one open circular arc.");
            double angle = Math.Atan2(Cross(u,v), Dot(u,v));
            Require(Math.Abs(angle) < Math.PI-1e-7 && Math.Abs(r*Math.Abs(angle)-arcLength) <= Tol,
                "Select a bend below 180 degrees.");
            bool swap = (c-start).Length <= Tol || (d-start).Length <= Tol;
            Vec2 first = swap ? Leg(start,c,d) : Leg(start,a,b);
            Vec2 last = swap ? Leg(end,a,b) : Leg(end,c,d);
            Require(first.Length > Tol && last.Length > Tol && first.Length+last.Length <= 20000 &&
                    (start+first-end-last).Length > Tol, "Use two distinct open legs.");
            double sense = Math.Sign(angle);
            Require((first.Normalized()+u.Normalized().Perp*sense).Length < 1e-5 &&
                    (last.Normalized()-v.Normalized().Perp*sense).Length < 1e-5,
                    "Add tangent relations at both arc ends. Check line direction.");
            double bend = (r + thickness/2)*Math.Abs(angle);
            var spec = new HingeFieldSpec { HeightMm=width, ThicknessMm=thickness, KerfMm=kerf,
                BendRadiusMm=r, Pattern=pattern ?? throw new ArgumentNullException(nameof(pattern)),
                RunOutThroughEdges=false };
            // Reserve half a pitch on either side for the widest zigzag or wave.
            double inset = Math.Max(.2, spec.PitchMm/2) + kerf/2;
            spec.WidthMm = bend-2*inset;
            spec.OriginXmm = first.Length+inset;
            Require(spec.WidthMm >= 2*spec.PitchMm && spec.PitchMm > kerf &&
                bend/spec.PitchMm * width/thickness < 100000, "Adjust bend size or pitch for a usable preview.");
            var field = HingeFieldGenerator.Generate(spec);
            Require(field.Paths.Count >= 2, "No usable cuts. Increase board width or bend size.");
            foreach (var path in field.Paths)
            {
                Require(path.Points.Count >= 2 && path.Arcs.Count == 0 && path.Length > 0, "Invalid slot.");
                foreach (var p in path.Points)
                    Require(p.X >= first.Length+kerf/2-1e-8 && p.X <= first.Length+bend-kerf/2+1e-8 &&
                            p.Y >= kerf/2-1e-8 && p.Y <= width-kerf/2+1e-8, "Slot outside bend region.");
            }
            return new ProfilePlan { Radius=r, AngleRad=angle, Start=first.Length, End=first.Length+bend,
                Length=first.Length+bend+last.Length, Field=field };
        }

        public DxfExportRequest Export() => new DxfExportRequest {
            Outline = new CutPath(new[]{new Vec2(0,0), new Vec2(Length,0),
                new Vec2(Length,Width), new Vec2(0,Width)}) { IsClosed=true },
            Field=Field, SheetWidthMm=Length, SheetHeightMm=Width, MarginMm=0, IncludeSheetFrame=false
        };
    }
}
