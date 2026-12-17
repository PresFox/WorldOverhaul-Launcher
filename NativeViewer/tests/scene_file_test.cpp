#include "scene_file.h"
#include "scene_curve.h"
#include "rail_preview_course.h"
#include <cassert>
#include <chrono>
#include <fstream>
#include <cmath>
#include <iostream>

int main() {
    namespace fs=std::filesystem;
    using namespace native_viewer;
    const auto path=fs::temp_directory_path()/("viewer-scene-"+std::to_string(
        std::chrono::steady_clock::now().time_since_epoch().count())+".xml");
    const auto game=path.parent_path()/"game";
    auto parse=[&](const std::string& xml) {
        std::ofstream(path,std::ios::binary)<<xml;
        return read_scene_file(path,game);
    };
    auto reject=[&](const std::string& xml) {
        try{parse(xml);}catch(const std::invalid_argument&){return;}
        assert(false);
    };
    auto s=parse(R"(<scene version="1">
        <!-- forward reference and rotated road -->
        <infrastructure>
            <crossing id="c" road="r" railway="t" closed="true"/>
            <railway id="t" definition="WorldOverhaul/rail.ini" x="-4" z="11"/>
            <road id="r" definition="street.ini" x="6" z="2" yaw="90"/>
            <junction id="j" type="X" definition="other.ini" trafficLights="true"/>
        </infrastructure>
        <world size="550" timeOfDay="19:45" season="harvest"/>
        <vehicles>
            <vehicle id="a" from="r" script="script.ini"/>
            <vehicle id="other" from="r" script="script.ini" volume="0.4"
                     particles="false" animation="false" soundRole="off"/>
        </vehicles>
        <buildings><building id="b" renderConfig="one &amp; two/renderconfig.ini"/></buildings>
        <vegetation>
            <tree id="oak" type="oak_internal" x="2" z="3"/>
            <grove id="birch" type="birch_internal" x="0" z="0" width="20" length="10" count="12" seed="42"/>
            <grass id="field" x="0" z="0" radius="8" density="0.25" seed="7"/>
        </vegetation>
    </scene>)");
    assert(s.size==550&&s.season==SceneSeason::Harvest&&s.hour==19.75f);
    const auto& a=s.vehicles.at(0);
    const auto& other=s.vehicles.at(1);
    assert(a.particles&&a.animation&&a.volume==.15f&&a.sound_role=="auto");
    assert(!other.particles&&!other.animation&&other.volume==.4f&&other.sound_role=="off");
    assert(s.segments.size()==3&&s.segments[0].definition==game/"WorldOverhaul/rail.ini");
    assert(s.segments[1].definition==path.parent_path()/"street.ini"&&s.segments[2].traffic_lights);
    assert(s.segments[0].curve==0&&s.segments[1].curve==0&&s.segments[2].curve==0);
    assert(s.buildings[0].config==path.parent_path()/"one & two/renderconfig.ini");
    assert(s.vegetation.size()==3);
    assert(s.vegetation[0].kind==SceneVegetation::Kind::Tree&&s.vegetation[0].id=="oak"&&s.vegetation[0].type=="oak_internal");
    assert(s.vegetation[1].kind==SceneVegetation::Kind::Grove&&s.vegetation[1].count==12&&s.vegetation[1].seed==42);
    assert(s.vegetation[1].width==20&&s.vegetation[1].length==10);
    assert(s.vegetation[2].kind==SceneVegetation::Kind::Grass&&s.vegetation[2].radius==8&&s.vegetation[2].density==.25f&&s.vegetation[2].seed==7);
    auto defaults=parse("<scene><world/><vegetation><grove id='g' type='oak' x='0' z='0' width='2' length='4' count='1'/><grass id='f' x='0' z='0' width='2' length='4'/></vegetation></scene>");
    assert(defaults.vegetation[0].count==1&&defaults.vegetation[0].seed==1&&defaults.vegetation[1].density==1&&defaults.vegetation[1].seed==1);
    auto& c=s.crossings.at(0);
    assert(c.closed&&std::abs(c.at.x+4)<.001f&&std::abs(c.at.z-2)<.001f&&c.at.yaw==90);
    assert(std::abs(c.road_station+10)<.001f&&std::abs(c.rail_station+9)<.001f);
    auto curved=parse("<scene><world/><infrastructure><road id='r' definition='r' length='100' curve='90'/><railway id='t' definition='t' length='100' radius='63.661977'/></infrastructure></scene>");
    assert(curved.segments.size()==2&&std::abs(curved.segments[0].curve-90)<.001f);
    assert(std::abs(curved.segments[1].curve-90)<.001f);
    auto chain=parse(R"(<scene><world/><infrastructure>
        <road id="exit" definition="r" after="bend" length="40"/>
        <road id="entry" definition="r" length="40" z="-20"/>
        <road id="bend" definition="r" length="157.0796327" curve="90" after="entry"/>
    </infrastructure></scene>)");
    const auto& end=chain.segments[0].at;
    assert(std::abs(end.x-120)<.001f&&std::abs(end.z-100)<.001f&&end.yaw==90);
    assert(std::abs(chain.segments[0].chain_start-197.07963)<.001&&chain.segments[0].first_length==40);
    const RailPreviewCourse left({-50,0,50},100,-90);
    const auto quarter=left.at(25);
    assert(std::abs(quarter.yaw+std::numbers::pi_v<float>/8)<.00001f);
    assert(std::abs(quarter.x+4.84598f)<.001f&&std::abs(quarter.z-24.36238f)<.001f);
    assert(std::abs(scene_curve_frame(400,.001f,200).x-.00087266f)<.000001f);
    assert(scene_curve_intervals(25,90,1.5f,3)>=90);
    try { (void)scene_curve_intervals(10,180,1.f,4); assert(false); }
    catch(const std::invalid_argument&) {}
    reject("<scene><world/><infrastructure><road id='r' definition='r' after='missing'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='a' definition='r' after='b'/><road id='b' definition='r' after='a'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='a' definition='r'/><railway id='b' definition='t' after='a'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='a' definition='r'/><road id='b' definition='r' x='0' after='a'/></infrastructure></scene>");
    assert(parse("<scene><world/><infrastructure><road id='r' definition='r' length='100' radius='-63.661977'/></infrastructure></scene>").segments[0].curve<0);
    reject("<scene><world/><infrastructure><road id='r' definition='r' curve='181'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' curve='nan'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' radius='0'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' radius='inf'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' radius='10'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' curve='10' radius='572.96'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><junction id='j' definition='j' type='T' curve='10'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><junction id='j' definition='j' type='T' radius='100'/></infrastructure></scene>");
    reject("<scene><world size='64'/><infrastructure><road id='r' definition='r' x='-32.1' length='100' curve='180'/></infrastructure></scene>");
    // Both endpoints and the midpoint fit. The leftmost point, 30 degrees
    // before the midpoint of the semicircle, just crosses the edge.
    reject("<scene><world size='100'/><infrastructure><road id='r' definition='r' x='-46' yaw='30' length='100' curve='180'/></infrastructure></scene>");
    assert(parse("<scene><world size='100'/><infrastructure><road id='r' definition='r' x='-45' yaw='30' length='100' curve='180'/></infrastructure></scene>").segments.size()==1);
    try {
        parse("<scene><world/><infrastructure><road id='r' definition='r' curve='10'/><railway id='t' definition='t'/><crossing id='c' road='r' railway='t'/></infrastructure></scene>");
        assert(false);
    } catch(const std::invalid_argument& error) {
        assert(std::string(error.what()).find("put a straight segment at the crossing")!=std::string::npos);
    }
    assert(parse("<scene><world timeOfDay='5.125'/></scene>").hour==5.125f);
    reject("<scene><world/></scene><scene/>");
    reject("<scene><world/>");
    reject("<scene/>");
    reject("<scene><world/><world/></scene>");
    reject("<scene><world season='fall'/></scene>");
    reject("<scene><world timeOfDay='23:60'/></scene>");
    reject("<scene><world size='nan'/></scene>");
    reject("<scene><world size='0'/></scene>");
    reject("<scene><world size='1000m'/></scene>");
    for(auto invalid:{
        "<tree id='t' x='0' z='0'/>",
        "<tree id='t' type='oak' x='0' z='0' width='1'/>",
        "<grove id='g' type='oak' x='0' z='0' width='2'/>",
        "<grove id='g' type='oak' x='0' z='0' radius='2' width='2' length='2'/>",
        "<grass id='g' x='0' z='0' radius='2' width='2' length='2'/>",
        "<grove id='g' type='oak' x='0' z='0' width='2' length='2' count='1.5'/>",
        "<grove id='g' type='oak' x='0' z='0' width='2' length='2'/>",
        "<grove id='g' type='oak' x='0' z='0' width='2' length='2' count='4097'/>",
        "<grass id='g' x='0' z='0' width='2' length='2' density='1.1'/>",
        "<grass id='g' x='0' z='0' width='2' length='2' seed='-1'/>",
        "<tree id='t' type='oak' x='2000' z='0'/>",
        "<grove id='g' type='oak' x='0' z='0' radius='0'/>",
        "<tree id='t' type='oak' x='0' z='0'/><grass id='t' x='0' z='0' width='2' length='2'/>"})
        reject(std::string("<scene><world size='64'/><vegetation>")+invalid+"</vegetation></scene>");
    reject("<scene><world size='64'/><vegetation><grove id='g' type='oak' x='31' z='0' width='4' length='2' count='1'/></vegetation></scene>");
    reject("<scene><world/><vegetation><grove id='g' type='oak' radius='40' count='4096'/><tree id='t' type='oak'/></vegetation></scene>");
    reject("<scene><world size='64'/><vegetation><grass id='g' x='0' z='0' radius='33'/></vegetation></scene>");
    reject("<scene><world/><citizens><citizen id='a' toZ='501'/></citizens></scene>");
    reject("<scene><world/><citizens><citizen id='a' seed='1.5'/></citizens></scene>");
    reject("<scene><world/><citizens><citizen id='a' era='future'/></citizens></scene>");
    reject("<scene><world/><vehicles><vehicle id='a' from='r' script='script.ini' offset='-1'/></vehicles></scene>");
    for(auto invalid:{"particles='maybe'","animation='0'","volume='-1'","volume='1.1'"})
        reject(std::string("<scene><world/><vehicles><vehicle id='a' from='r' script='script.ini' ")+invalid+"/></vehicles></scene>");
    reject("<!DOCTYPE scene [<!ENTITY x '42'>]><scene><world size='&x;'/></scene>");
    for(auto invalid:{
        "<road id='r' definition='r' x='500' yaw='90'/>",
        "<road id='r' definition='r' length='-5'/>",
        "<road id='r' definition='r' rotaton='90'/>",
        "<junction id='r' definition='r' type='Y'/>",
        "<junction id='r' definition='r' type='X' trafficLights='yes'/>",
        "<road id='r' definition='r'/><railway id='r' definition='r'/>",
        "<crossing id='c' road='r' railway='t'/>",
        "<road id='r' definition='r'/><railway id='t' definition='t'/><crossing id='c' road='r' railway='t'/>",
        "<road id='r' definition='r'/><railway id='t' definition='t' yaw='90' z='60'/><crossing id='c' road='r' railway='t'/>"})
        reject(std::string("<scene><world/><infrastructure>")+invalid+"</infrastructure></scene>");
    fs::remove(path);
    std::cout<<"Scene XML and reference checks passed.\n";
}
