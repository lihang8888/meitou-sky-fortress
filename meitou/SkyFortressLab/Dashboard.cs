// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Game.Ui;

namespace SkyFortressLab;

public sealed partial class Bridge
{
    string live="",brake="",meter="",tab="",caption="";
    static readonly Vector4 Mint=new(.56f,.97f,.84f,1),Amber=new(1,.77f,.4f,1),Warn=new(1,.5f,.4f,1);
    void RegisterMeters(UiRegistration r)
    {
        glass=r.RegisterStyle("instrument",new UiStyle {Background=Vector4.Zero,Text=Vector4.One,TextAlign="Center"});
        push=r.RegisterStyle("switch",new UiStyle {Background=Vector4.Zero,Text=new(1,.95f,.84f,1),
            Hover=new(1,.91f,.66f,.15f),Active=new(0,0,0,.32f),TextAlign="Center"});
        live=r.RegisterStyle("engaged",new UiStyle {Background=new(.025f,.24f,.20f,.62f),
            Text=new(.87f,1,.95f,1), Hover=new(.12f,.42f,.38f,1), Active=new(.06f,.24f,.24f,1),TextAlign="Center"});
        brake=r.RegisterStyle("stop",new UiStyle {Background=new(.46f,.17f,.12f,1),
            Text=new(1,.94f,.84f,1), Hover=new(.62f,.24f,.15f,1), Active=new(.29f,.1f,.07f,1),TextAlign="Center"});
        meter=r.RegisterStyle("dial",new UiStyle {Background=new(.063f,.052f,.037f,.87f),
            Text=new(.94f,.91f,.81f,1),TextAlign="Center"});
        tab=r.RegisterStyle("page",new UiStyle {Background=new(.09f,.086f,.065f,.5f),
            Text=new(.85f,.9f,.88f,1),Hover=new(.21f,.29f,.29f,1),Active=new(.1f,.34f,.31f,1),TextAlign="Center"});
        caption=r.RegisterStyle("caption",new UiStyle {Background=new(.085f,.066f,.042f,.48f),
            Text=Amber,TextAlign="Center"});
    }

    readonly record struct Cell(string Text,string? Cmd=null,float Weight=1,bool Active=false,string Tip="",Vector4? Ink=null);
    const float Pitch=32;
    static string WindTip(ShipView s)=>!s.Parked || s.Moor<1 ? "系泊完成后自动开启" :
        s.Station ? "点击关闭风电，本次系泊期间保持关闭" : "点击开启风电";
    static string State(ShipView s)=>s.Editing ? "布置中" : s.Building ? "已锁定" : s.Landing ? "降落中" :
        s.Ramp && s.Extension<1 ? "放梯中" : !s.Ramp && s.Extension>0 ? "收梯中" :
        s.Parked && s.Moor<1 ? "系泊中" : !s.Parked && (s.Moor>0 || s.Fold>0) ? "解缆中" :
        s.Station && s.Fold<1 ? "展翼中" : s.Station && s.Charging ? "充电中" :
        s.Station ? "发电中" : s.Parked ? "已停泊" : s.Speed<0 ? "倒航" :
        s.Goal!=null ? "导航中" : s.Speed>0 ? "航行中" : "悬停";

    public UiNode Layout(string id,string panel,string button,string action,float viewport)
    {
        var s=ship;
        float width=Math.Min(1140,viewport-12);
        var root=new UiNode(id,UiNodeKind.Panel) {
            Placement=new(new(width),new(DashboardHeight(viewport)),new(-width/2,.5f),new(6)),
            Style=panel,Pickable=false,Visible=s!=null
        };
        if (s==null) return root;
        float top=MainHeight(viewport)+GridHeight;
        void Row(bool tabs,string? title,params Cell[] cells)
        {
            float x=3;
            float label=title==null ? 0 : Math.Min(width*.16f,112);
            float unit=(width-label-6)/cells.Sum(c=>c.Weight);
            void Draw(Cell c,float size,string style)
            {
                string? cmd=c.Cmd;
                var kind=cmd=="height" ? UiNodeKind.TextBox : cmd==null ? UiNodeKind.Label : UiNodeKind.Button;
                bool enabled=cmd switch
                {
                    "Board"=>s.Parked && s.Ramp && selected.Any(id=>!s.Riders.Contains(id)),
                    "Leave"=>s.Parked && s.Ramp && selected.Any(s.Riders.Contains),
                    "Station"=>s.Parked && s.Moor>=1,"Rescue"=>s.Crew>0,
                    _=>true
                };
                root.Children.Add(new UiNode(id+".metal"+root.Children.Count,UiNodeKind.Image) {
                    Placement=new(new(size-2),new(Pitch-2),new(x+1),new(top+1)),Pickable=false,
                    Image=Path.Combine(Art,style==caption || tabs ? "plate.png" : "rail.png"),Tint=Vector4.One
                });
                root.Children.Add(new UiNode(id+"."+(cmd?.Replace(' ', '_')??"value"+root.Children.Count),kind) {
                    Placement=new(new(size-2),new(Pitch-2),new(x+1),new(top+1)),
                    Style=!enabled ? meter : style.Length==0 ? panel : style,Text=c.Text,Action=cmd==null ? "" : action,Argument=cmd??"",
                    TextColour=enabled ? c.Ink : new Vector4(.62f,.62f,.6f,1),Pointer=Repeats(cmd) ? UiPointerEvents.Release : default,
                    Enabled=enabled,Pickable=cmd!=null,MaxLength=cmd=="height" ? 5 : 0,TextScale=width<600 ? .7f : width<900 ? .78f : .84f,Tooltip=c.Tip
                });
                x+=size;
            }
            if (title!=null) Draw(new(title),label,caption);
            foreach(var c in cells)
                Draw(c,c.Weight*unit,c.Cmd=="Stop" || c.Cmd=="Rescue" && confirmRescue ? brake :
                    c.Cmd==null ? meter : c.Active ? live : tabs ? tab : button);
            top+=Pitch;
        }
        void Line(string title,params Cell[] cells)=>Row(false,title,cells);

        Cell Preset(int berth,int flight)
        {
            int metres=s.Parked ? berth : flight;
            float offset=s.LockedAltitude ? s.FixedY-s.Position.Y+s.Clearance+132.3f : s.Altitude;
            return new($"{metres} m",$"Alt {metres*10}",Active:Math.Abs(offset-metres*10)<.5f,
                Tip:s.LockedAltitude ? "按此处离地高度重新锁定海拔" : "设置离地高度");
        }
        Instruments(root,id,action,viewport,s);
        if (selector!=Selector.None)
        {
            if (selector==Selector.Speed)
                Line("航速 m/s",new("慢速 2","Cruise 20",Active:s.Cruise==20),new("巡航 4","Cruise 40",Active:s.Cruise==40),
                    new("快航 7.5","Cruise 75",Active:s.Cruise==75),new("高速 11","Cruise 110",Active:s.Cruise==110),
                    new("全速 15","Cruise 150",Active:s.Cruise==150));
            else
                Line(invalidHeight ? (s.Parked ? "15.5~60" : "15.5~999") : s.Parked ? "系泊高度" : "离地高度",Preset(30,60),Preset(55,120),Preset(60,200),
                    new(metres,"height",Tip:s.Parked ? "收梯后调整系泊高度，15.5 至 60 米" : "按当前位置离地高度设定，15.5 至 999 米"),new("设高度","set"));
            return root;
        }
        if (!expanded) return root;

        top+=5;
        Row(true,null,new("航行","flight",Active:page==Page.Flight),new("甲板","deck",Active:page==Page.DeckOps),
            new("镜头","view",Active:page==Page.View),new("船务","systems",Active:page==Page.Systems),
            new("能源","energy",Active:page==Page.Energy));
        switch (page)
        {
            case Page.Flight:
                float d=s.Goal is { } g ? Vector2.Distance(new(s.Position.X,s.Position.Z),new(g.X,g.Z))/10 : 0;
                string remaining=d>=1000 ? $"{d/1000:F2} km" : $"{d:F0} m";
                Line("m/s",new(aiming ? "请点击地面" : s.Goal!=null ? "剩余 "+remaining : "暂无航点",Weight:1.72f,Ink:Mint),
                    new("2","Cruise 20",Active:s.Cruise==20),new("4","Cruise 40",Active:s.Cruise==40),
                    new("7.5","Cruise 75",Active:s.Cruise==75),new("11","Cruise 110",Active:s.Cruise==110),
                    new("15","Cruise 150",Active:s.Cruise==150),new(s.Follow ? "随地飞行" : "固定海拔","Follow",1.36f,s.Follow,s.Follow ? "点击改为固定海拔" : "点击改为随地飞行"));
                Line("高度",new(invalidHeight ? (s.Parked ? "15.5~60" : "15.5~999") : s.HeightLabel,Weight:1.55f,Ink:invalidHeight ? Warn : null),
                    Preset(30,60),Preset(55,120),Preset(60,200),
                    new(metres,"height",Tip:s.Parked ? "收梯后调整系泊高度，15.5 至 60 米" : "输入船体离地高度，15.5 至 999 米"),new("设高度","set",1.15f));
                if (Drive)
                    Line("操舵",new(Manual ? "直驾 开" : "直驾 关","manual",1.55f,Manual,Manual ? "点击关闭直驾，恢复镜头控制" : "点击开启高级直驾。W / S 调速，A / D 转向，Q / E 升降，X 刹车。直驾缩小地形余量"),
                        new("左转","Turn -15"),new("前进","Throttle 10"),new("后退","Throttle -10"),new("右转","Turn 15"));
                else Line("操舵",new(s.Building ? "请先解锁船位" : s.Parked ? "先升空，再右键地面或地图导航" : "切换驾驶后可右键地面或地图导航",Weight:3),
                    s.Building ? new("船位锁定") : new("进入驾驶","helm"));
                break;
            case Page.DeckOps:
                int aboard=selected.Count(s.Riders.Contains);
                int waiting=s.Roster.Count(r=>r.Blocked);
                int queued=s.Roster.Where(r=>selected.Contains(r.Id)).Sum(r=>r.Queued);
                Line("船员",new($"在船 {s.Crew}"),new($"执勤 {s.Roster.Count(r=>r.Assigned)}"),
                    new($"前往梯脚 {s.Approaching}",Weight:1.25f),new($"通行中 {s.Roster.Count(r=>r.Crossing)}",Weight:1.16f),
                    new(s.Routing ? "计算路线中" : $"受阻 {waiting}",Weight:1.16f,Ink:waiting>0 ? Warn : Mint));
                Line("选中队员",new($"在船 {aboard}/{selected.Length}",Weight:1.3f),
                    aboard>0 ? new("定位","inspect",Tip:"镜头移至首位选中船员的当前位置") : new("未选船员"),
                    aboard>0 ? new("集合","rally",Tip:"选中的船员步行到船首主甲板，中断当前工作") : new("集合"),
                    aboard>0 ? new("停步","halt",Tip:"停止选中船员并清除后续路线，在梯上时先走到安全端") : new("停步"),
                    new("登船","Board",Tip:"放梯后，选中的地面队员走舷梯登船"),new("下船","Leave",Tip:"放梯后，选中的船员走舷梯下船"));
                Line("路线",new(queued>0 ? $"待走地点合计 {queued}" : selected.Length==0 ? "先选择队员" :
                        aboard==0 && !s.Ramp ? "停泊放梯后可登船" : "Shift + 右键追加地点",Weight:2.36f,Ink:Mint),
                    new($"房屋 {s.Rooms.Length}"),new($"在建 {s.Unfinished}"),new("重寻路","Repath",Tip:"重新计算甲板通路"));
                break;
            case Page.View:
                Line("镜头模式",new("自由","free",Active:camera.Mode==DeckCamera.Lens.Free),
                    new("跟随","followCam",Active:camera.Mode==DeckCamera.Lens.Follow),
                    new("尾随","tail",Active:camera.Mode==DeckCamera.Lens.Tail),new(camera.Automatic ? "自动切换 开" : "自动切换 关","autoCam",1.55f,camera.Automatic,camera.Automatic ? "点击关闭自动跟随，保留当前镜头" : "点击开启自动跟随，停稳后恢复自由镜头"));
                Line("观察位置",new(Cutaway ? "-1 机舱" : camera.Layer,"layer",Tip:"切换主甲板、炮台层和上方"),
                    new(camera.HoldHeight ? "锁高 开" : "锁高 关","lock",Active:camera.HoldHeight,Tip:camera.HoldHeight ? "点击解除自由镜头锁高" : "点击在船边保持观察高度"),
                    new(autoSection ? "自动剖视 开" : "自动剖视 关","autoSection",1.5f,autoSection,autoSection ? "点击关闭自动剖视，手动切层" : "点击开启自动剖视，跟随或单选船员进入机舱时自动切层"),
                    selected.Any(s.Riders.Contains) ? new("定位队员","inspect") : new("未选船员"));
                Line("操作",new Cell(camera.Mode==DeckCamera.Lens.Tail ? "拖动环视，松开后镜头逐渐回到船尾" :
                    "Ctrl + G 回到甲板中央，切换队伍模式保留航点",Ink:Mint));
                break;
            case Page.Energy:
                var e=s.Energy;
                Line("电源",new(!s.Station ? "风电 关" : $"风电 {e.Wind:0}","Station",1.2f,s.Station,WindTip(s)),
                    new($"轮机 {s.Supply-e.Other-e.Wind:0}",Weight:1.3f),
                    new($"其他 {e.Other:0}",Weight:1.1f),
                    new(e.Auxiliary ? "已并网" : "已断网","aux",1.1f,e.Auxiliary,e.Auxiliary ? "点击断开其他发电设施，保留设备开关" : "点击接入其他发电设施"));
                Line("电容",new(s.Capacity>0 ? $"{s.Charge:0}/{s.Capacity:0}" : "未安装",Weight:1.3f),
                    new(e.Mode switch {BankMode.Auto=>"自动",BankMode.Reserve=>"保底 25%",BankMode.ChargeOnly=>"只充电",_=>"已隔离"},
                        "bank",1.14f,e.Mode!=BankMode.Off,e.Mode switch {BankMode.Auto=>"点击改为保底，每组保留 25% 电量",
                            BankMode.Reserve=>"点击改为只充电，停止放电",BankMode.ChargeOnly=>"点击隔离电容，停止充放电",_=>"点击恢复自动充放电"}),
                    new(s.Flow>0 ? $"充入 {s.Flow:0}" : s.Flow<0 ? $"放出 {-s.Flow:0}" : "待机"),
                    new(s.Shortfall>0 ? $"缺电 {s.Shortfall:0}" : $"负载 {s.Demand:0}",Weight:1.2f,Ink:s.Shortfall>0 ? Warn : Mint));
                Line("供油",new($"油库 {e.Oil}/{ShipTown.OilCapacity}",Weight:1.6f,Ink:e.Oil>0 ? Mint : Amber,
                        Tip:$"输油终端在线 {e.Online}/{e.Pumps}，待入库 {e.Buffered} 份。各轮机另有 {e.Motors.Sum(m=>m?.Fuel ?? 0)} 份整油。总阀只管出库"),
                    new(e.Feed ? "总阀 开" : "总阀 关","feed",1,e.Feed,e.Feed ? "点击关闭总阀，保留机内燃料" : "点击开启总阀，为启动且开阀的轮机补油，每台最多预存 20 份"),
                    selected.Any(s.Riders.Contains) ? new("送油入库","deposit",Tip:"选中船员将随身燃料送到左舷油库，未携带时先去甲板仓库取一叠") : new("请选船员"),
                    selected.Any(s.Riders.Contains) ? new("直接加油","refuel",Tip:"选中船员绕过总阀，给缺油轮机直接补一份") : new("直接加油"));
                string[] names=["左外","左内","右外","右内"];
                for(int i=0;i<4;i++)
                {
                    string name=names[i]+"轮机";
                    if (e.Motors[i] is not { } motor) { Line(name,new Cell("未安装")); continue; }
                    bool dry=motor.Fuel==0 && !motor.Burning;
                    string state=motor.Broken ? "故障" : !motor.On ? "停机" : dry ? "缺油" : $"出力 {motor.Output:0}";
                    Line(motor.Site==focusPlant ? "> "+name : name,new(state,Weight:1.25f,Ink:motor.Broken || motor.On && dry ? Warn : null),
                        new($"余油 {motor.Fuel}/{ShipTown.Buffer}"+(motor.Burning ? "+" : ""),Tip:"+ 表示另有一份正在消耗的燃料"),
                        new(motor.Valve ? "分阀 开" : "分阀 关","valve:"+motor.Site,1,motor.Valve,motor.Valve ? "点击关闭分阀，停止给本机补油" : "点击开启分阀，总阀也开启时自动补油"),
                        new(motor.On ? "电源 开" : "电源 关","motor:"+motor.Site,1,motor.On,motor.On ? "点击停机，停止自动补油" : "点击启动轮机"));
                }
                break;
            case Page.Systems:
                Line("供给",new($"发电 {s.Supply:F0}"),new($"用电 {s.Demand:F0}",Ink:s.Shortfall>0 ? Warn : null),
                    new(s.Capacity>0 ? $"储能 {s.Charge:0}/{s.Capacity:0}" : "无电容",Weight:1.65f,Ink:s.Charging ? Mint : null),new($"储水 {s.Water}",Tip:$"含终端余水。供水终端通电 {s.LiveTaps}/{s.Taps}，接入用水设备 {s.WaterUsers}"));
                Line("设施",new($"炮台 {s.Guns}"),new($"能源 · {s.Running.Length} 台","energyPanel",Weight:1.3f,Tip:"打开全船电网和供油控制"),
                    new(s.Station ? "风电 开" : "风电 关","Station",1.2f,s.Station,WindTip(s)),
                    new(s.Lights ? "船灯 开" : "船灯 关","Lights",Active:s.Lights,Tip:s.Lights ? "点击关闭船灯和炮灯" : "点击开启船灯和炮灯"),
                    s.Building ? new("已锁船",Tip:"点击顶栏左侧的已锁船解除锁定") : new("未锁船","Build",Tip:"点击取消航点并锁定船位"));
                Line("维护",new("诊断","Status",Tip:"查看归属本船的设施与船员数量"),
                    new("补燃料","refuel",Tip:"选中船员带一份燃料去轮机，再回原处。没带燃料会先到船上仓库取"),
                    new("取水","water",Tip:"船员优先去有水的供水终端，否则去机舱取水，再走回原处"),
                    new(confirmRescue ? "中断全员工作" : "仅限卡住时",Weight:1.35f,Ink:confirmRescue ? Warn : Amber),
                    new(confirmRescue ? "确认召回" : "全员召回","Rescue",1.15f,Tip:"所有船员移回中央，不召回地面人员"));
                break;
        }
        return root;
    }
}
