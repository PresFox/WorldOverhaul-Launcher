#include "scene_file.h"
#include "scene_crossing_groups.h"
#include "scene_curve.h"
#include "scene_geometry_budget.h"
#include "rail_preview_course.h"
#include <cassert>
#include <chrono>
#include <fstream>
#include <cmath>
#include <iostream>

int main() {
    namespace fs=std::filesystem;
    using namespace native_viewer;
    {
        SceneGeometryBudget budget;
        // A 3.86 km double-track drawing alone used 4,624 individual sleepers.
        for(std::size_t i=0;i<4624;++i)budget.add_model(ModelShaderProfile::Sleeper);
        // The train-spotting map uses more than 4,096 deck slices. Pillars,
        // masts and signals use the same shader but stay in the prop budget.
        for(std::size_t i=0;i<SceneGeometryBudget::guideway_limit;++i)
            budget.add_model(ModelShaderProfile::Infrastructure,true);
        for(std::size_t i=0;i<SceneGeometryBudget::model_limit;++i)budget.add_model(ModelShaderProfile::Infrastructure);
        for(std::size_t i=4624;i<SceneGeometryBudget::sleeper_limit;++i)budget.add_model(ModelShaderProfile::Sleeper);
        budget.add_indices(SceneGeometryBudget::index_limit);
        const auto limit=[](auto add,const char* message) {
            try{add();assert(false);}
            catch(const std::invalid_argument& error){assert(std::string(error.what()).find(message)!=std::string::npos);}
        };
        limit([&]{budget.add_model(ModelShaderProfile::Sleeper);},"railway sleepers");
        limit([&]{budget.add_model(ModelShaderProfile::Infrastructure,true);},"guideway slices");
        limit([&]{budget.add_model(ModelShaderProfile::Generic);},"placed models");
        limit([&]{budget.add_indices(1);},"surface indices");
    }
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
    const auto relief=parse("<scene><world heightmap='hills.png' minHeight='-15' maxHeight='70' waterLevel='-10'/></scene>");
    assert(relief.heightmap==path.parent_path()/"hills.png"&&relief.min_height==-15&&relief.max_height==70&&relief.water_level==-10);
    assert(!relief.flowing_water);
    {
        const auto river=parse(R"(<scene>
            <flowingWater speed="4.5" warmup="120">
                <spring x="-28" z="7" flow="3.5" radius="4"/>
                <spring x="15" z="0" flow="20"/>
            </flowingWater>
            <world size="64" heightmap="valley.png" waterLevel="0"/>
            <cameras><camera id="bank"><key time="0" x="0" y="25" z="-10" lookX="0" lookY="10" lookZ="0"/></camera></cameras>
        </scene>)");
        assert(river.water_level==0&&river.flowing_water&&river.flowing_water->speed==4.5f&&river.flowing_water->warmup==120);
        const auto& springs=river.flowing_water->springs;
        assert(springs.size()==2&&springs[0].x==-28&&springs[0].z==7&&springs[0].flow==3.5f&&springs[0].radius==4);
        assert(springs[1].radius==0);
        const std::string source="<spring x='0' z='0' flow='1'/>";
        const auto xml=[](const std::string& items,const std::string& settings="") {
            return "<scene><flowingWater "+settings+">"+items+"</flowingWater><world size='64'/></scene>";
        };
        const auto plain=parse(xml(source));
        assert(!plain.water_level&&plain.flowing_water&&plain.flowing_water->speed==1&&plain.flowing_water->warmup==0);
        const auto window=parse("<scene><flowingWater initial='river.water'/><world size='2500'/></scene>");
        assert(window.flowing_water->initial==path.parent_path()/"river.water"&&window.flowing_water->springs.empty());
        const auto added=parse("<scene><world size='2500'/><flowingWater initial='river.water'>"+source+"</flowingWater></scene>");
        assert(added.flowing_water->springs.size()==1);
        reject(xml(source,"initial='river.water'"));
        reject("<scene><world size='2500'/><flowingWater initial=''/></scene>");
        reject("<scene><world size='2500'/><flowingWater initial='   '/></scene>");
        for(auto invalid:{"speed='0.099'","speed='61'","speed='inf'","warmup='-1'","warmup='3601'","warmup='1s'","typo='1'"})
            reject(xml(source,invalid));
        for(auto invalid:{"","<river/>","<spring z='0' flow='1'/>","<spring x='0' flow='1'/>","<spring x='0' z='0'/>",
            "<spring x='0' z='0' flow='0'/>","<spring x='0' z='0' flow='100001'/>","<spring x='0' z='0' flow='nan'/>",
            "<spring x='32.1' z='0' flow='1'/>","<spring x='0' z='-30' radius='2.01' flow='1'/>",
            "<spring x='0' z='0' flow='1' radius='-1'/>","<spring x='0' z='0' flow='1' typo='1'/>"})
            reject(xml(invalid));
        std::string many;
        for(int i=0;i<128;++i)many+=source;
        assert(parse(xml(many,"speed='60' warmup='3600'")).flowing_water->springs.size()==128);
        reject(xml(many+source));
        reject("<scene><world/><flowingWater>"+source+"</flowingWater><flowingWater>"+source+"</flowingWater></scene>");
    }
    reject("<scene><world heightmap='hills.png' minHeight='10' maxHeight='10'/></scene>");
    reject("<scene><world maxHeight='50'/></scene>");
    reject("<scene><world heightmap='hills.png' maxHeight='nan'/></scene>");
    const auto elevated=parse(R"(<scene><world/><infrastructure>
        <railway id="b" definition="beam" after="a" radius="400" pillars="none"/>
        <railway id="a" definition="beam" height="10" length="120">
            <pillar station="-60"/><pillar station="30"/>
        </railway>
        <road id="below" definition="road" yaw="90"/>
    </infrastructure></scene>)");
    assert(elevated.segments[0].height==10&&elevated.segments[0].end_height==10&&elevated.segments[0].no_pillars);
    assert(elevated.segments[1].height==10&&elevated.segments[1].end_height==10);
    assert(elevated.segments[1].pillar_stations==std::vector<float>({-60,30}));
    assert(!elevated.segments.back().height&&!elevated.segments.back().end_height);
    const auto slopes=parse(R"(<scene><world heightmap="hills.png"/><infrastructure>
        <railway id="level" definition="beam" after="descent" height="11.5"/>
        <railway id="descent" definition="beam" after="ascent" endHeight="11.5"/>
        <railway id="ascent" definition="beam" height="10" endHeight="13.25" curve="12"/>
        <railway id="ground-end" definition="track" after="ground"/>
        <railway id="ground" definition="track" x="30"/>
    </infrastructure></scene>)");
    assert(slopes.segments[0].height==11.5f&&slopes.segments[0].end_height==11.5f);
    assert(slopes.segments[1].height==13.25f&&slopes.segments[1].end_height==11.5f);
    assert(slopes.segments[2].height==10&&slopes.segments[2].end_height==13.25f);
    assert(!slopes.segments[3].height&&!slopes.segments[3].end_height);
    assert(!slopes.segments[4].height&&!slopes.segments[4].end_height);
    reject(R"(<scene><world/><infrastructure>
        <railway id="a" definition="beam" height="10" endHeight="12"/>
        <railway id="b" definition="beam" after="a" height="10"/>
    </infrastructure></scene>)");
    reject(R"(<scene><world/><infrastructure>
        <railway id="a" definition="track"/>
        <railway id="b" definition="beam" after="a" endHeight="12"/>
    </infrastructure></scene>)");
    const auto invalid_rail=[&](const std::string& element){
        reject("<scene><world/><infrastructure><railway id='a' definition='m' height='10'/>"+element+"</infrastructure></scene>");
    };
    invalid_rail("<railway id='b' definition='m' after='a' height='15'/>");
    invalid_rail("<railway id='b' definition='m' height='-1'/>");
    invalid_rail("<railway id='b' definition='m' endHeight='12'/>");
    invalid_rail("<railway id='b' definition='m' after='a' endHeight='0'/>");
    invalid_rail("<railway id='b' definition='m' after='a' endHeight='100.01'/>");
    invalid_rail("<railway id='b' definition='m' after='a' endHeight='nan'/>");
    invalid_rail("<road id='b' definition='r' endHeight='12'/>");
    invalid_rail("<railway id='b' definition='m'><pillar station='0'/></railway>");
    invalid_rail("<railway id='b' definition='m' after='a'><pillar station='51'/></railway>");
    invalid_rail("<railway id='b' definition='m' after='a'><pillar station='0'/><pillar station='0'/></railway>");
    invalid_rail("<railway id='b' definition='m' after='a' pillars='none'><pillar station='0'/></railway>");
    invalid_rail("<road id='r' definition='road' yaw='90'/><crossing id='c' railway='a' road='r'/>");
    auto film=parse(R"(<scene><world/>
        <cameras active="follow">
          <camera id="pass" target="diesel">
            <key time="0" x="20" y="12" z="0" fov="20" ease="smooth"/>
            <key time="4" x="4" fov="40"/>
          </camera>
          <camera id="follow" target="diesel" follow="true">
            <key time="0" x="3" y="2" z="-10" lead="4" fov="15"/>
          </camera>
          <camera id="static">
            <key time="0" x="1" y="12" z="4" lookX="1" lookY="12" lookZ="6" ease="hold"/>
            <key time="1" y="40"/>
          </camera>
        </cameras>
        <vehicles><vehicle id="diesel" from="track" script="script.ini"/></vehicles>
        <infrastructure><railway id="track" definition="track.ini"/></infrastructure>
    </scene>)");
    assert(film.default_camera=="follow"&&film.cameras.size()==3);
    const auto opening=parse(R"(<scene><world/><cameras start="map" active="film">
        <camera id="film"><key time="0" x="0" y="12" z="0" lookX="1" lookY="12" lookZ="1"/></camera>
        <camera id="map"><key time="0" x="-4" y="22" z="3" lookX="0" lookY="11" lookZ="2"/></camera>
        </cameras></scene>)");
    assert(opening.start_camera=="map"&&opening.default_camera=="film");
    reject("<scene><world/><cameras start='missing'/></scene>");
    reject("<scene><world/><cameras start='moving'><camera id='moving'>"
           "<key time='0' x='0' y='11' z='0' lookX='0' lookY='11' lookZ='1'/>"
           "<key time='2' x='2'/></camera></cameras></scene>");
    auto view=film.cameras[0].sample(1,{0,10,0});
    assert(view.x==17.5f&&view.y==12&&view.pitch==0&&view.fov==23.125f);
    assert(film.cameras[0].sample(10).fov==40);
    assert(film.cameras[0].sample(0).fov==20);
    view=film.cameras[1].sample(3,{10,10,5},1.570796327f);
    assert(std::abs(view.x)<.001f&&std::abs(view.z-2)<.001f&&view.y==12&&view.fov==15);
    assert(film.cameras[2].sample(.9).y==12&&film.cameras[2].sample(1).y==40);
    reject("<scene><world/><cameras><camera id='bad'/></cameras></scene>");
    reject("<scene><world/><cameras active='bad'/></scene>");
    reject("<scene><world/><cameras><camera id='c' target='missing'><key time='0' x='0' y='11' z='5'/></camera></cameras></scene>");
    const std::string first="<scene><world/><cameras><camera id='c'><key time='0' x='0' y='11' z='5' lookX='0' lookY='11' lookZ='0'/>";
    const auto telephoto=parse(first+"<key time='1' fov='1.89844'/></camera></cameras></scene>");
    assert(telephoto.cameras[0].sample(1).fov==camera_min_fov_degrees);
    for(auto invalid:{"time='0'","time='1' fov='0'","time='1' fov='1.89'","time='1' fov='121'","time='1' ease='bad'"})
        reject(first+"<key "+invalid+"/></camera></cameras></scene>");
    auto s=parse(R"(<scene version="1">
        <!-- forward reference and rotated road -->
        <infrastructure>
            <crossing id="c" road="r" railway="t" closed="true"/>
            <railway id="t" definition="WorldOverhaul/rail.ini" x="-4" z="11"/>
            <road id="r" definition="street.ini" x="6" z="2" yaw="90" roadsideObjects="false"/>
            <junction id="j" type="X" definition="other.ini" trafficLights="true"/>
        </infrastructure>
        <world size="550" timeOfDay="19:45" season="harvest"/>
        <vehicles>
            <vehicle id="a" from="r" script="script.ini" gap="0.35" acceleration="0.8" braking="1.7">
                <wagon script="WorldOverhaul/wagons/covered/script.ini" count="2"/>
                <wagon script="local-wagon.ini"/>
            </vehicle>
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
    assert(a.gap==.35f&&a.acceleration==.8f&&a.braking==1.7f);
    assert(a.wagons.size()==2&&a.wagons[0].count==2&&a.wagons[1].count==1);
    assert(!a.cargo&&!a.fill&&!a.wagons[0].cargo&&!a.wagons[0].fill);
    assert(a.wagons[0].script==game/"WorldOverhaul/wagons/covered/script.ini");
    assert(a.wagons[1].script==path.parent_path()/"local-wagon.ini");
    assert(!other.particles&&!other.animation&&other.volume==.4f&&other.sound_role=="off");
    assert(other.gap==0&&other.acceleration==0&&other.braking==0&&other.wagons.empty());
    {
        const auto loads=parse(R"(<scene><world/><vehicles>
            <vehicle id="train" from="rail" script="head.ini" cargo="coal" fill="0.35">
                <wagon script="covered.ini"/>
                <wagon script="covered.ini" fill="0.6" count="3"/>
                <wagon script="flat.ini" cargo="Slab_A-2"/>
                <wagon script="flat.ini" cargo="steel" fill="1" count="2"/>
                <wagon script="flat.ini" fill="0"/>
            </vehicle>
            <vehicle id="truck" from="road" script="truck.ini" cargo="gravel"/>
            <vehicle id="unloaded" from="road" script="truck.ini" fill="0">
                <wagon script="trailer.ini" fill="0"/>
            </vehicle>
        </vehicles></scene>)");
        const auto& train=loads.vehicles.at(0);
        const auto& wagons=train.wagons;
        assert(train.cargo=="coal"&&train.fill==.35f&&wagons.size()==5);
        assert(!wagons[0].cargo&&!wagons[0].fill);
        assert(!wagons[1].cargo&&wagons[1].fill==.6f&&wagons[1].count==3);
        assert(wagons[2].cargo=="Slab_A-2"&&!wagons[2].fill);
        assert(wagons[3].cargo=="steel"&&wagons[3].fill==1.f&&wagons[3].count==2);
        assert(!wagons[4].cargo&&wagons[4].fill==0.f);
        assert(loads.vehicles[1].cargo=="gravel"&&!loads.vehicles[1].fill);
        assert(!loads.vehicles[2].cargo&&loads.vehicles[2].fill==0.f&&loads.vehicles[2].wagons.at(0).fill==0.f);
    }
    assert(s.segments.size()==3&&s.segments[0].definition==game/"WorldOverhaul/rail.ini");
    assert(s.segments[1].definition==path.parent_path()/"street.ini"&&s.segments[2].traffic_lights);
    assert(!s.segments[1].roadside_objects&&s.segments[2].roadside_objects);
    reject("<scene><world/><infrastructure><road id='r' definition='r' roadsideObjects='invalid'/></infrastructure></scene>");
    assert(s.segments[0].curve==0&&s.segments[1].curve==0&&s.segments[2].curve==0);
    assert(s.buildings[0].config==path.parent_path()/"one & two/renderconfig.ini");
    assert(s.vegetation.size()==3);
    assert(s.vegetation[0].kind==SceneVegetation::Kind::Tree&&s.vegetation[0].id=="oak"&&s.vegetation[0].type=="oak_internal");
    assert(s.vegetation[1].kind==SceneVegetation::Kind::Grove&&s.vegetation[1].count==12&&s.vegetation[1].seed==42);
    assert(s.vegetation[1].width==20&&s.vegetation[1].length==10);
    assert(s.vegetation[2].kind==SceneVegetation::Kind::Grass&&s.vegetation[2].radius==8&&s.vegetation[2].density==.25f&&s.vegetation[2].seed==7);
    auto defaults=parse("<scene><world/><vegetation><grove id='g' type='oak' x='0' z='0' width='2' length='4' count='1'/><grass id='f' x='0' z='0' width='2' length='4'/></vegetation></scene>");
    assert(defaults.vegetation[0].count==1&&defaults.vegetation[0].seed==1&&defaults.vegetation[1].density==1&&defaults.vegetation[1].seed==1);
    std::string many_trees="<scene><world/><vegetation>";
    for(unsigned i=0;i<50000;++i)
        many_trees+="<tree id='tree"+std::to_string(i)+"' type='oak'/>";
    many_trees+="<grass id='grass' x='0' z='0' width='2' length='2'/></vegetation></scene>";
    assert(many_trees.size()>1024*1024);
    assert(parse(many_trees).vegetation.size()==50001);
    reject("<scene><world/>"+std::string(16*1024*1024,' ')+"</scene>");
    std::string general_limit="<scene><world/><vegetation>";
    for(unsigned i=0;i<512;++i)
        general_limit+="<grass id='grass"+std::to_string(i)+"' x='0' z='0' width='2' length='2'/>";
    general_limit+="</vegetation></scene>";
    // Keep the 512-item allowance for groves and grass while explicit trees
    // remain subject to the separate combined tree limit.
    auto many_general=parse(general_limit);
    assert(many_general.vegetation.size()==512);
    reject(general_limit.substr(0,general_limit.size()-std::string("</vegetation></scene>").size())+
        "<grass id='overflow' x='0' z='0' width='2' length='2'/></vegetation></scene>");
    auto cumulative=parse("<scene><world/><vegetation><grove id='g' type='oak' x='0' z='0' width='2' length='2' count='49999'/><tree id='t' type='oak'/></vegetation></scene>");
    assert(cumulative.vegetation.size()==2);
    reject("<scene><world/><vegetation><grove id='g' type='oak' x='0' z='0' width='2' length='2' count='49999'/><tree id='t' type='oak'/><tree id='u' type='oak'/></vegetation></scene>");
    reject("<scene><world/><vegetation><tree id='shared' type='oak'/><grove id='shared' type='oak' x='0' z='0' width='2' length='2' count='1'/></vegetation></scene>");
    auto& c=s.crossings.at(0);
    assert(c.closed&&std::abs(c.at.x+4)<.001f&&std::abs(c.at.z-2)<.001f&&c.at.yaw==90);
    assert(std::abs(c.road_station+10)<.001f&&std::abs(c.rail_station+9)<.001f);
    auto curved_crossing=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="r" x="0" z="19.6686" yaw="90"/>
        <railway id="t" definition="t" curve="90"/>
        <crossing id="c" road="r" railway="t"/>
    </infrastructure></scene>)");
    const auto& curved_cross=curved_crossing.crossings[0];
    assert(std::abs(curved_cross.rail_station-20)<.02f);
    assert(std::abs(curved_cross.road_station-3.119)<.03f);
    assert(std::abs(curved_cross.at.x-3.119)<.03f&&std::abs(curved_cross.at.z-19.6686)<.02f);
    assert(std::abs(curved_cross.at.yaw-90)<.001f);
    auto curved_road=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="r" curve="90"/>
        <railway id="t" definition="t" yaw="90"/>
        <crossing id="c" road="r" railway="t"/>
    </infrastructure></scene>)");
    assert(std::abs(curved_road.crossings[0].road_station)<.001f&&
           std::abs(curved_road.crossings[0].rail_station)<.001f);
    assert(std::abs(curved_road.crossings[0].at.yaw)<.001f);
    auto both_curved=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="r" curve="90"/>
        <railway id="t" definition="t" yaw="90" curve="-90"/>
        <crossing id="c" road="r" railway="t"/>
    </infrastructure></scene>)");
    assert(std::abs(both_curved.crossings[0].road_station)<.001f&&
           std::abs(both_curved.crossings[0].rail_station)<.001f);
    assert(std::abs(both_curved.crossings[0].at.yaw)<.001f);
    auto diagonal=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="r" yaw="90"/>
        <railway id="t" definition="t" yaw="45"/>
        <crossing id="c" road="r" railway="t"/>
    </infrastructure></scene>)");
    assert(diagonal.crossings.size()==1);
    std::map<std::string,RoadPreviewData> pieces;
    pieces["r"].width=pieces["s"].width=8;
    pieces["t"].width=pieces["u"].width=3;
    auto skewed=crossing_groups(diagonal,pieces);
    assert(skewed.size()==1&&std::abs(skewed[0].rail_width-(8+3*std::sqrt(2.f)))<.001f);
    auto four=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="r" x="-4.25"/><road id="s" definition="r" x="4.25"/>
        <railway id="t" definition="t" yaw="90" z="-1.75"/>
        <railway id="u" definition="t" yaw="-90" z="1.75"/>
        <crossing id="c" road="r" railway="t"/><crossing id="d" road="r" railway="u"/>
        <crossing id="e" road="s" railway="t"/><crossing id="f" road="s" railway="u"/>
    </infrastructure></scene>)");
    auto groups=crossing_groups(four,pieces);
    assert(groups.size()==1&&std::abs(groups[0].at.x)<.001f&&std::abs(groups[0].at.z)<.001f);
    assert(std::abs(groups[0].rail_width-6.5f)<.001f&&std::abs(groups[0].road_width-16.5f)<.001f);
    four.crossings.resize(2);
    assert(crossing_groups(four,pieces).size()==1);
    four.crossings[1].closed=true;
    assert(crossing_groups(four,pieces).size()==2);
    four.crossings[1].closed=false;
    four.crossings[1].at.z=25;
    assert(crossing_groups(four,pieces).size()==2);
    auto narrow=parse(R"(<scene><world/><infrastructure>
        <road id="r" definition="gravel" yaw="90" x="133.248"/>
        <railway id="t" definition="narrow" yaw="180" x="136.148"/>
        <railway id="u" definition="narrow" yaw="180" x="130.348"/>
        <crossing id="left" road="r" railway="t" closed="true"/>
        <crossing id="right" road="r" railway="u" closed="true"/>
    </infrastructure></scene>)");
    pieces["t"].width=pieces["u"].width=1.8f;
    const auto narrow_sites=crossing_groups(narrow,pieces);
    assert(narrow_sites.size()==1&&narrow_sites.front().pairs.size()==2);
    assert(std::abs(narrow_sites.front().at.x-133.248f)<.001f);
    assert(std::abs(narrow_sites.front().rail_width-7.6f)<.001f);
    narrow.crossings[1].set="other";
    assert(crossing_groups(narrow,pieces).size()==2);
    narrow.crossings[1].set.clear();
    narrow.crossings[1].at.x=125;
    assert(crossing_groups(narrow,pieces).size()==2);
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
    const auto footpaths=parse(R"(<scene><world heightmap="hills.png"/><infrastructure>
        <footpath id="exit" definition="path.ini" after="bend" length="40"/>
        <footpath id="entry" definition="WorldOverhaul/path.ini" length="40" z="-20" era="old"/>
        <footpath id="bend" definition="path.ini" after="entry" length="157.0796327" radius="100"/>
    </infrastructure></scene>)");
    assert(footpaths.segments.size()==3);
    for(const auto& path_segment:footpaths.segments) {
        assert(path_segment.kind==SceneSegmentKind::Footpath);
        assert(!path_segment.height&&!path_segment.end_height);
    }
    assert(footpaths.segments[1].definition==game/"WorldOverhaul/path.ini"&&footpaths.segments[1].era==L"old");
    assert(std::abs(footpaths.segments[2].curve-90)<.001f);
    const auto& exit=footpaths.segments[0].at;
    assert(std::abs(exit.x-end.x)<.001f&&std::abs(exit.z-end.z)<.001f&&std::abs(exit.yaw-end.yaw)<.001f);
    const auto reject_path=[&](const std::string& elements) {
        reject("<scene><world/><infrastructure>"+elements+"</infrastructure></scene>");
    };
    reject_path("<road id='a' definition='r'/><footpath id='b' definition='p' after='a'/>");
    reject_path("<footpath id='a' definition='p'/><road id='b' definition='r' after='a'/>");
    reject_path("<railway id='a' definition='r'/><footpath id='b' definition='p' after='a'/>");
    reject_path("<junction id='a' definition='r' type='T'/><footpath id='b' definition='p' after='a'/>");
    reject_path("<footpath id='a' definition='p' after='b'/><footpath id='b' definition='p' after='a'/>");
    reject_path("<footpath id='p' definition='p' height='10'/>");
    reject_path("<footpath id='p' definition='p' endHeight='10'/>");
    reject_path("<footpath id='p' definition='p' type='T'/>");
    reject_path("<footpath id='p' definition='p' trafficLights='true'/>");
    reject_path("<footpath id='p' definition='p'/><signal id='s' railway='p' station='0'/>");
    reject_path("<footpath id='p' definition='p'/><railway id='t' definition='t' yaw='90'/><crossing id='c' road='p' railway='t'/>");
    reject_path("<road id='r' definition='r'/><footpath id='p' definition='p' yaw='90'/><crossing id='c' road='r' railway='p'/>");
    assert(parse(R"(<scene><world/><infrastructure>
        <junction id="a" definition="r" type="T"/>
        <road id="b" definition="r" after="a"/>
    </infrastructure></scene>)").segments[1].chain_start==100);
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
    reject("<scene><world/><infrastructure><road id='r' definition='r'/><railway id='t' definition='t' yaw='44'/><crossing id='c' road='r' railway='t'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r'/><railway id='t' definition='t' height='5' yaw='90'/><crossing id='c' road='r' railway='t'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r' curve='90'/><railway id='t' definition='t' curve='90'/><crossing id='c' road='r' railway='t'/></infrastructure></scene>");
    reject("<scene><world/><infrastructure><road id='r' definition='r'/><railway id='t' definition='t'/><crossing id='a' road='r' railway='t'/><crossing id='b' road='r' railway='t'/></infrastructure></scene>");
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
        "<grove id='g' type='oak' x='0' z='0' width='2' length='2' count='50001'/>",
        "<grass id='g' x='0' z='0' width='2' length='2' density='1.1'/>",
        "<grass id='g' x='0' z='0' width='2' length='2' seed='-1'/>",
        "<tree id='t' type='oak' x='2000' z='0'/>",
        "<grove id='g' type='oak' x='0' z='0' radius='0'/>",
        "<tree id='t' type='oak' x='0' z='0'/><grass id='t' x='0' z='0' width='2' length='2'/>"})
        reject(std::string("<scene><world size='64'/><vegetation>")+invalid+"</vegetation></scene>");
    reject("<scene><world size='64'/><vegetation><grove id='g' type='oak' x='31' z='0' width='4' length='2' count='1'/></vegetation></scene>");
    assert(parse("<scene><world/><vegetation><grove id='g' type='oak' radius='400' count='50000'/></vegetation></scene>").vegetation[0].count==50000);
    reject("<scene><world size='64'/><vegetation><grass id='g' x='0' z='0' radius='33'/></vegetation></scene>");
    reject("<scene><world/><citizens><citizen id='a' toZ='501'/></citizens></scene>");
    reject("<scene><world/><citizens><citizen id='a' seed='1.5'/></citizens></scene>");
    reject("<scene><world/><citizens><citizen id='a' era='future'/></citizens></scene>");
    reject("<scene><world/><vehicles><vehicle id='a' from='r' script='script.ini' offset='-1'/></vehicles></scene>");
    {
        const std::string start="<scene><world/><vehicles><vehicle id='a' from='r' script='head.ini' ";
        const std::string end="</vehicles></scene>";
        const std::string longest(80,'a');
        assert(parse(start+"cargo='"+longest+"'/>"+end).vehicles.at(0).cargo==longest);
        for(const auto& invalid:std::vector<std::string>{
            "cargo=''","cargo='../coal'","cargo='steel.nmf'","cargo='bad name'","cargo='"+longest+"a'",
            "cargo='coal' fill='-0.1'","cargo='coal' fill='1.1'","cargo='coal' fill='nan'","fill='0.5'"
        }) {
            reject(start+invalid+"/>"+end);
            reject(start+"><wagon script='w.ini' "+invalid+"/></vehicle>"+end);
        }
    }
    assert(parse("<scene><world/><vehicles><vehicle id='a' from='r' script='head.ini'><wagon script='w.ini' count='31'/></vehicle></vehicles></scene>").vehicles[0].wagons[0].count==31);
    for(auto invalid:{
        "<wagon script='w.ini' count='0'/>",
        "<wagon script='w.ini' count='1.5'/>",
        "<wagon script='w.ini' count='32'/>",
        "<wagon script='w.ini'/><wagon script='x.ini' count='31'/>",
        "<wagon script='w.ini' count='-1'/>",
        "<wagon script='w.ini' bogus='1'/>",
    })reject(std::string("<scene><world/><vehicles><vehicle id='a' from='r' script='head.ini'>")+invalid+"</vehicle></vehicles></scene>");
    for(auto invalid:{"gap='-1'","gap='26'","acceleration='-1'","braking='-1'","acceleration='nan'"})
        reject(std::string("<scene><world/><vehicles><vehicle id='a' from='r' script='script.ini' ")+invalid+"/></vehicles></scene>");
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
