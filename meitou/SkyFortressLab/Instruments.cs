// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Game.Ui;

namespace SkyFortressLab;

public sealed partial class Bridge
{
    internal string Art {get;init;}="Instruments";
    string glass="",push="";
    enum Selector { None, Speed, Height }
    Selector selector;
    static bool Split(float width)=>width<1070;
    static float MainHeight(float viewport)=>Split(viewport) ? 88 : 54;
    const float GridHeight=22;
    float DashboardHeight(float viewport)=>MainHeight(viewport)+GridHeight+(selector!=Selector.None ? Pitch+2 : expanded ? 5+(page==Page.Energy ? 8 : 4)*Pitch : 0);

    void Instruments(UiNode root,string id,string action,float viewport,ShipView s)
    {
        bool split=Split(viewport);
        float width=Math.Min(viewport-12,1140);
        float left=4;
        float span=split ? width-8 : Math.Min(width*.61f,674);
        float scale=span/674;
        int index=0;
        string Key()=>id+".g"+index++;
        void Image(string image,float x,float y,float w,float h,float angle=0)
        {
            root.Children.Add(new UiNode(Key(),UiNodeKind.Image) {
                Placement=new(new(w),new(h),new(x),new(y)),Image=Path.Combine(Art,image+".png"),
                ImageAngle=angle,Pickable=false,Tint=Vector4.One
            });
        }
        void Label(string text,float x,float y,float w,float h,Vector4 ink,float font)
        {
            root.Children.Add(new UiNode(Key(),UiNodeKind.Label){
                Placement=new(new(w),new(h),new(x),new(y)),Pickable=false,
                Style=glass,Text=text,TextColour=ink,TextScale=font
            });
        }
        void Hit(string cmd,string text,string tip,float x,float y,float w,float h,float font)
        {
            root.Children.Add(new UiNode(id+"."+cmd.Replace(' ','_'),UiNodeKind.Button) {
                Placement=new(new(w),new(h),new(x),new(y)),Style=push,Text=text,TextScale=font,
                Pickable=true,Action=action,Argument=cmd,Tooltip=tip,Pointer=cmd=="heights" ? UiPointerEvents.Wheel : default
            });
        }
        void Switch(Cell c,float x,float y,float w,float h)
        {
            Image(c.Cmd=="Stop" ? "stop" : c.Active ? "active" : "switch",x+1,y,w-2,h);
            Hit(c.Cmd!,c.Text,c.Tip,x+1,y,w-2,h,w<61 ? .69f : .79f);
        }
        void Gauge(string name,string title,string value,float units,float degrees,string? cmd,Vector4 ink)
        {
            float w=units*scale;
            float diameter=Math.Min(46,w*.39f);
            Image("glass",left+1,4,w-2,46);
            Image(name,left+3,27-diameter/2,diameter,diameter);
            Image("needle",left+3,27-diameter/2,diameter,diameter,degrees*MathF.PI/180);
            float read=left+diameter+4;
            float room=w-diameter-7;
            Label(title,read,6,room-(cmd==null ? 0 : 12),18,Amber,scale<.87f ? .59f : .66f);
            float font=Math.Min(scale<.87f ? .73f : .86f,(room-7)/(18*Math.Max(1,value.Sum(ch=>ch>127 ? 1f : .56f))));
            Label(value,read,22,room,24,ink,font);
            if (cmd!=null)
            {
                bool open=selector==(cmd=="speeds" ? Selector.Speed : Selector.Height);
                Image("caret",left+w-20,13,9,5,open ? MathF.PI : 0);
                Hit(cmd,"",cmd=="speeds" ? "航速表 · 点击选择五档航速" : $"目标 · {s.HeightLabel}　当前离地 {(s.Clearance+132.3f)/10:F1} 米，海拔 {s.Position.Y/10:F1} 米。下方为船底中央净空。点击选档，滚轮每格 5 米。"+(s.Parked ? $"升空后目标离地 {s.FlightHeight/10:0.#} 米。" : ""),left+1,4,w-2,46,.75f);
            }
            left+=w;
        }

        Image("rail",0,0,width,MainHeight(viewport));
        Switch(new(s.Building ? "已锁船" : Drive ? "驾驶 G" : "队伍 G",s.Building ? "Build" : "mode",Active:Drive,
            Tip:s.Building ? "点击解除船位锁定" : Drive ? "点击切到队伍模式，保留航点" : "点击切到驾驶模式，保留航点"),left,5,80*scale,44);
        left+=80*scale;
        Image("glass",left+1,4,86*scale-2,46);
        Label(Manual ? "直驾" : "状态",left,6,86*scale,18,Amber,.66f);
        Label(State(s),left,22,86*scale,24,Mint,.8f);
        left+=86*scale;
        Gauge("speed",s.Cruise switch {20=>"慢速",40=>"巡航",75=>"快航",110=>"高速",150=>"全速",_=>"定速"},speed.Length>0 ? speed : $"{s.Speed/10:F1} m/s",148,
            -135+270*Math.Clamp(Math.Abs(s.Speed)/Helm.MaxCruise,0,1),"speeds",Mint);
        int yaw=((int)MathF.Round(s.Yaw*180/MathF.PI)%360+360)%360;
        Gauge("compass","航向",$"{yaw:000}°",111,yaw,null,new(.94f,.92f,.8f,1));
        string arrow=s.Vertical>0 ? "^" : s.Vertical<0 ? "v" : "-";
        Gauge("alt",s.HeightLabel,$"{arrow}净空{s.Clearance/10:F1}m",166,
            -135+270*Math.Clamp((s.Clearance+132.3f)/(s.Parked ? Helm.MaxBerth : Math.Max(2000,s.Altitude)),0,1),"heights",s.Clearance<15 ? Warn : s.Clearance<40 ? Amber : Mint);
        foreach(int sign in new[]{-1,1})
        {
            Switch(new(sign<0 ? "-5" : "+5","Rise "+sign*50,Tip:s.Parked ? "收梯后调整系泊高度 5 米，最高 60 米" : "目标高度调整 5 米"),left,5,41.5f*scale,44);
            left+=41.5f*scale;
        }
        List<Cell> quick=[new("镜头 "+camera.Label,"camera",1.63f,camera.Mode!=DeckCamera.Lens.Free,camera.Mode switch {DeckCamera.Lens.Free=>"点击跟随飞艇",DeckCamera.Lens.Follow=>"点击切到尾随镜头",_=>"点击切到自由镜头"}),
            new("回中","focus",Tip:"Ctrl + G 回到船中央"),
            new(Cutaway ? "机舱 -1" : "甲板","section",1.25f,Cutaway,Cutaway ? "点击回甲板，或按 Shift+G" : "点击看机舱，或按 Shift+G"),
            new(s.Parked ? "升空" : "降落",s.Parked ? "Takeoff" : "Land",Active:s.Landing,Tip:s.Parked ? "点击升空并进入驾驶模式" : "点击降落，停稳后进入队伍模式")];
        if (s.Parked) quick.Add(new(s.Extension is >0 and <1 ? (s.Ramp ? "放梯中" : "收梯中") : s.Ramp ? "梯已放" : "梯已收","Ramp",Active:s.Ramp,Tip:s.Ramp ? "点击收起舷梯" : "点击放下舷梯"));
        if (Drive) quick.Add(new(aiming ? "选点中" : "选航点","aim",1.32f,aiming,aiming ? "点击取消选点" : "点击后在场景中选择航点"));
        quick.Add(new("刹车","Stop",Tip:"取消航点并减速至停止"));
        quick.Add(new(expanded ? "收起" : "展开","more",Active:expanded));
        if (split) left=4;
        // A separate strip is always visible, including during native
        // building placement. It reads this carrier's grid only.
        float y=MainHeight(viewport);
        Image("rail",0,y,width,GridHeight);
        float column=(width-8)/5;
        bool brown=s.Shortfall>.001f;
        void Readout(int i,string text,Vector4 ink)
        {
            float x=4+column*i;
            Image("glass",x+1,y+1,column-2,GridHeight-2);
            Label(text,x,y,column,GridHeight,ink,width<700 ? .62f : .73f);
        }
        Readout(0,$"船员 {s.Crew}",Amber);
        Readout(1,$"发电 {s.Supply:0}",Mint);
        Readout(2,$"用电 {s.Demand:0}",brown ? Warn : Mint);
        Readout(3,s.Capacity>0 ? $"储能 {100*s.Charge/s.Capacity:0.#}%" : "无电容",s.Charge>0 ? Mint : Amber);
        Readout(4,brown ? $"缺电 {s.Shortfall:0.#}" : s.Flow>0 ? $"充电 +{s.Flow:0}" :
            s.Flow<0 ? $"放电 {s.Flow:0}" : "电网平衡",brown ? Warn : s.Flow<0 ? Amber : Mint);
        Hit("grid","","管理发电、备用电力与轮机供油",4,y,width-8,GridHeight,.7f);
        float unit=(width-left-4)/quick.Sum(c=>c.Weight);
        foreach(var c in quick)
        {
            Switch(c,left,split ? 52 : 5,unit*c.Weight,split ? 32 : 44);
            left+=unit*c.Weight;
        }
    }
}
