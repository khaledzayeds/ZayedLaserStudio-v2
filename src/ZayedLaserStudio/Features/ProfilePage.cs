using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;
using ZayedLaser.Geometry;
using ZayedLaserStudio.Core;
using Kind = SolidWorks.Interop.swconst.swPropertyManagerPageControlType_e;

namespace ZayedLaserStudio.Features
{
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class ProfilePage : IPropertyManagerPage2Handler9, IDisposable
    {
        readonly Action release;
        readonly Panel view = new Panel { BackColor=Color.White, Width=240, Height=115 };
        IPropertyManagerPage2 page;
        IPropertyManagerPageLabel summary, status;
        Vec2[] points;
        double arcLength, width=60, thickness, kerf, minimum;
        int index;
        bool reverse, accepted, ready;
        ProfilePlan plan;
        string error;
        internal ProfilePage(Action done) { release=done; view.Paint+=Draw; view.Resize+=(s,e)=>view.Invalidate(); }

        static Vec2 Mm(object obj)
        {
            var p=(ISketchPoint)obj;
            return new Vec2(p.X*1000,p.Y*1000);
        }

        void Read(IModelDoc2 doc)
        {
            var sel=(ISelectionMgr)doc.SelectionManager;
            const string hint="Exit sketch editing and select one 2D sketch in the tree (line, tangent arc, line).";
            if (doc.SketchManager.ActiveSketch!=null || sel.GetSelectedObjectCount2(-1)!=1 ||
                sel.GetSelectedObjectType3(1,-1)!=(int)swSelectType_e.swSelSKETCHES)
                throw new ArgumentException(hint);
            var feature=sel.GetSelectedObject6(1,-1) as IFeature;
            var sketch=feature?.GetSpecificFeature2() as ISketch;
            if(sketch==null || sketch.Is3D()) throw new ArgumentException(hint);
            var lines=new List<Vec2>();
            ISketchArc arc=null;
            foreach(ISketchSegment seg in (object[])sketch.GetSketchSegments() ?? Array.Empty<object>())
            {
                if(seg.ConstructionGeometry) continue;
                if(seg.GetType()==(int)swSketchSegments_e.swSketchLINE)
                {
                    var line=(ISketchLine)seg;
                    lines.Add(Mm(line.GetStartPoint2()));
                    lines.Add(Mm(line.GetEndPoint2()));
                }
                else if(seg.GetType()==(int)swSketchSegments_e.swSketchARC && arc==null)
                {
                    arc=(ISketchArc)seg;
                    arcLength=seg.GetLength()*1000;
                }
                else throw new ArgumentException(hint);
            }
            if(lines.Count!=4 || arc==null) throw new ArgumentException(hint);
            lines.Add(Mm(arc.GetStartPoint2()));
            lines.Add(Mm(arc.GetEndPoint2()));
            lines.Add(Mm(arc.GetCenterPoint2()));
            points=lines.ToArray();
        }

        internal void Show(ISldWorks app, StudioSettings settings)
        {
            Read((IModelDoc2)app.ActiveDoc);
            thickness=settings.DefaultThicknessMm;
            kerf=settings.DefaultKerfMm;
            minimum=settings.DefaultMinBendRadiusMm;
            int result=0;
            var flags=swPropertyManagerPageOptions_e.swPropertyManagerOptions_OkayButton |
                      swPropertyManagerPageOptions_e.swPropertyManagerOptions_CancelButton |
                      swPropertyManagerPageOptions_e.swPropertyManagerOptions_DisableSelection;
            page=(IPropertyManagerPage2)app.CreatePropertyManagerPage("From Profile | Flat DXF",(int)flags,this,ref result);
            if(page==null || result!=0) throw new InvalidOperationException("Cannot create profile page ("+result+")");
            var group=(IPropertyManagerPageGroup)page.AddGroupBox(1,"Bend Only · mm",
                (int)(swAddGroupBoxOptions_e.swGroupBoxOptions_Visible|swAddGroupBoxOptions_e.swGroupBoxOptions_Expanded));
            object Add(int id,Kind type,string name) => group.AddControl2(id,(short)type,name,
                (short)swPropertyManagerPageControlLeftAlign_e.swControlAlign_LeftEdge,
                (int)(swAddControlOptions_e.swControlOptions_Visible|swAddControlOptions_e.swControlOptions_Enabled),name);
            void Number(int id,string name,double value,double min,double max,double step)
            {
                Add(id+10,Kind.swControlType_Label,name);
                var box=(IPropertyManagerPageNumberbox)Add(id,Kind.swControlType_Numberbox,name);
                box.SetRange2((int)swNumberboxUnitType_e.swNumberBox_UnitlessDouble,min,max,true,step,step*10,step/10);
                box.Value=value;
            }
            Number(2,"Board width",width,1,3000,1);
            Number(3,"Thickness",thickness,.5,25,.1);
            Number(4,"Kerf",kerf,0,2,.01);
            Add(15,Kind.swControlType_Label,"Living hinge pattern");
            var combo=(IPropertyManagerPageCombobox)Add(5,Kind.swControlType_Combobox,"Pattern");
            combo.Height=70;
            combo.AddItems(HingePatternTable.All.Select(p=>p.NameEn).ToArray());
            combo.CurrentSelection=0;
            Add(6,Kind.swControlType_Checkbox,"Reverse profile");
            Add(7,Kind.swControlType_Label,"Inside arc · neutral axis at t/2");
            summary=(IPropertyManagerPageLabel)Add(8,Kind.swControlType_Label,"Flat length");
            status=(IPropertyManagerPageLabel)Add(9,Kind.swControlType_Label,"Bend interval");
            var host=(IPropertyManagerPageWindowFromHandle)Add(10,Kind.swControlType_WindowFromHandle,"Flat preview");
            host.Height=85;
            if(!host.SetWindowHandlex64(view.Handle.ToInt64())) throw new InvalidOperationException("Preview host unavailable.");
            Add(11,Kind.swControlType_Label,"OK opens Save DXF · prototype");
            ready=true;
            if(page.Show2(0)!=0) throw new InvalidOperationException("Cannot display From Profile.");
            Refresh();
        }

        void Refresh()
        {
            if(!ready) return;
            plan=null;
            try
            {
                plan=ProfilePlan.Create(points[0],points[1],points[2],points[3],points[4],points[5],points[6],
                    arcLength,width,thickness,kerf,HingePatternTable.All[index],reverse);
                summary.Caption=$"Flat {plan.Length:0.###} · R {plan.Radius:0.##} · {plan.AngleRad*180/Math.PI:0.##}°";
                status.Caption=$"Bend {plan.Start:0.###} – {plan.End:0.###}"+(plan.Radius<minimum || !plan.Field.IsSafe?" (!)":"");
            }
            catch(Exception ex)
            {
                plan=null;
                error=ex.Message;
                summary.Caption="Cannot export";
                status.Caption=error;
            }
            view.Invalidate();
        }

        void Draw(object sender,PaintEventArgs e)
        {
            if(plan==null || view.Width<=12 || view.Height<=12) return;
            double s=Math.Min((view.Width-12)/plan.Length,(view.Height-12)/plan.Width);
            float X(double x)=>(float)(6+x*s);
            float Y(double y)=>(float)(view.Height-6-y*s);
            e.Graphics.FillRectangle(Brushes.LightBlue,X(plan.Start),Y(plan.Width),(float)((plan.End-plan.Start)*s),(float)(plan.Width*s));
            e.Graphics.DrawRectangle(Pens.Black,6,Y(plan.Width),(float)(plan.Length*s),(float)(plan.Width*s));
            foreach(var path in plan.Field.Paths)
                e.Graphics.DrawLines(Pens.DarkBlue,path.Points.Select(p=>new PointF(X(p.X),Y(p.Y))).ToArray());
        }

        public void OnNumberboxChanged(int id,double value)
        {
            if(id==2) width=value;
            if(id==3) thickness=value;
            if(id==4) kerf=value;
            Refresh();
        }
        public void OnComboboxSelectionChanged(int id,int item) { if(id==5) index=item; Refresh(); }
        public void OnCheckboxCheck(int id,bool value) { if(id==6) reverse=value; Refresh(); }
        public void OnClose(int reason)
        {
            ready=false;
            accepted=reason==(int)swPropertyManagerPageCloseReasons_e.swPropertyManagerPageClose_Okay;
        }
        public void AfterClose()
        {
            try
            {
                if(!accepted) return;
                if(plan==null) { MessageBox.Show(error,"From Profile"); return; }
                var warnings=new List<string>(plan.Field.Warnings);
                if(plan.Radius<minimum) warnings.Add($"Inside radius below configured minimum ({minimum:0.##} mm).");
                if(warnings.Count>0 && MessageBox.Show(string.Join(System.Environment.NewLine,warnings)+"\nSave for review only?",
                    "Check bend",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                using(var save=new SaveFileDialog { Filter="DXF (*.dxf)|*.dxf",FileName="Profile-flat.dxf",RestoreDirectory=true })
                    if(save.ShowDialog()==DialogResult.OK) DxfExport.Save(save.FileName,plan.Export());
            }
            catch(Exception ex) { MessageBox.Show(ex.Message,"From Profile"); }
            finally { Dispose(); }
        }
        internal void Cancel() { try { page?.Close(false); } finally { Dispose(); } }
        public void Dispose() { ready=false; page=null; view.Dispose(); release(); }

        // Other callbacks required by the SOLIDWORKS COM interface.
        public void AfterActivation() {}
        public Boolean OnHelp() => default;
        public Boolean OnPreviousPage() => default;
        public Boolean OnNextPage() => default;
        public Boolean OnPreview() => default;
        public void OnWhatsNew() {}
        public void OnUndo() {}
        public void OnRedo() {}
        public Boolean OnTabClicked(Int32 v0) => default;
        public void OnGroupExpand(Int32 v0, Boolean v1) {}
        public void OnGroupCheck(Int32 v0, Boolean v1) {}
        public void OnOptionCheck(Int32 v0) {}
        public void OnButtonPress(Int32 v0) {}
        public void OnTextboxChanged(Int32 v0, String v1) {}
        public void OnComboboxEditChanged(Int32 v0, String v1) {}
        public void OnListboxSelectionChanged(Int32 v0, Int32 v1) {}
        public void OnSelectionboxFocusChanged(Int32 v0) {}
        public void OnSelectionboxListChanged(Int32 v0, Int32 v1) {}
        public void OnSelectionboxCalloutCreated(Int32 v0) {}
        public void OnSelectionboxCalloutDestroyed(Int32 v0) {}
        public Boolean OnSubmitSelection(Int32 v0, Object v1, Int32 v2, ref String v3) => default;
        public Int32 OnActiveXControlCreated(Int32 v0, Boolean v1) => default;
        public void OnSliderPositionChanged(Int32 v0, Double v1) {}
        public void OnSliderTrackingCompleted(Int32 v0, Double v1) {}
        public Boolean OnKeystroke(Int32 v0, Int32 v1, Int32 v2, Int32 v3) => default;
        public void OnPopupMenuItem(Int32 v0) {}
        public void OnPopupMenuItemUpdate(Int32 v0, ref Int32 v1) {}
        public void OnGainedFocus(Int32 v0) {}
        public void OnLostFocus(Int32 v0) {}
        public Int32 OnWindowFromHandleControlCreated(Int32 v0, Boolean v1) => default;
        public void OnListboxRMBUp(Int32 v0, Int32 v1, Int32 v2) {}
        public void OnNumberBoxTrackingCompleted(Int32 v0, Double v1) {}
    }
}
