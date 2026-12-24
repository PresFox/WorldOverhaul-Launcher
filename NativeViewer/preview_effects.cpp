#include "preview_effects.h"
#include "capture_metadata.h"
#include "engine_host.h"
#include "preview_nmf_validation.h"

namespace native_viewer {
namespace {
void require_preview_engine(const EngineHost& host) {
    // The animation binding table and sound/particle object sizes are verified
    // for this engine only. Leave all older viewer functions available.
    const auto* base=reinterpret_cast<const std::byte*>(host.module());
    const auto* dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    const auto* nt=reinterpret_cast<const IMAGE_NT_HEADERS64*>(base+dos->e_lfanew);
    if(nt->FileHeader.Machine!=IMAGE_FILE_MACHINE_AMD64 || nt->OptionalHeader.SizeOfImage!=0x1f3000 ||
       nt->FileHeader.TimeDateStamp!=0x6b05a4a4)
        throw std::runtime_error("Preview effects require C3D 1.2.0.9");
}
}

void PreviewEffects::attach(EngineHost& host, MeshLoader loader) {
    particle_pool_=std::make_unique<NativePreviewParticles>(host);
    if(!particle_folders_.empty()){
        require_preview_engine(host);
        std::vector<std::string> warnings;
        particle_pool_->load_folders(particle_folders_,warnings);
    }
    attach_channel(host,std::move(loader),*particle_pool_);
    for(auto& actor:vehicles_)actor->attach_channel(host,loader_,*particle_pool_);
}
void PreviewEffects::attach_channel(EngineHost& host, MeshLoader loader, NativePreviewParticles& pool) {
    host_=&host;
    particles_=&pool;
    loader_=std::move(loader);
    if(!clip_.animation.empty())load(clip_);
    if(!emitters_.empty())particles(emitters_);
    if(!sound_.event.empty())sound(sound_);
}
PreviewEffects& PreviewEffects::add_vehicle() {
    auto actor=std::make_unique<PreviewEffects>();
    actor->attach_channel(*host_,loader_,*particle_pool_);
    return *vehicles_.emplace_back(std::move(actor));
}
void PreviewEffects::detach() noexcept {
    for(auto& actor:vehicles_)actor->detach();
    audio_.stop();
    particles_=nullptr;
    particle_pool_.reset();
    animation_.reset();
    loader_={};
    host_=nullptr;
}
ModelBounds PreviewEffects::load(PreviewClip clip) {
    require_preview_engine(*host_);
    validate_preview_nmf(std::filesystem::u8path(clip.model));
    const auto path=std::filesystem::u8path(clip.animation);
    animation_=std::make_unique<NativePreviewAnimation>(*host_,loader_(clip),path,clip.position,clip.rotation);
    clip_=std::move(clip);
    return animation_->bounds();
}
void PreviewEffects::move_animation(SceneVector position, SceneVector rotation, double source_frame) {
    if (animation_) animation_->set_motion(position, rotation, source_frame);
}
void PreviewEffects::particle_folders(std::vector<VehicleParticleFolder> folders,std::vector<std::string>& warnings) {
    require_preview_engine(*host_);
    particle_pool_->load_folders(folders,warnings);
    particle_folders_=std::move(folders);
}
void PreviewEffects::particles(std::vector<PreviewEmitter> emitters,std::vector<std::string>* warnings) {
    if(!emitters.empty())require_preview_engine(*host_);
    particles_->set_emitters(emitters,!particle_pool_,warnings);
    emitters_=std::move(emitters);
}
void PreviewEffects::sound(PreviewSound value) {
    if(value.event.empty())audio_.clear();
    else {
        require_preview_engine(*host_);
        try { audio_.set_loop(*host_,value.event,value.position,value.volume,value.loop,value.pitch); }
        catch(...) { if(audio_.status().event.empty())sound_={}; throw; }
    }
    sound_=std::move(value);
}
void PreviewEffects::move_sound(SceneVector position, SceneVector velocity, float pitch, float gain, bool moving) {
    if (!host_ || sound_.event.empty()) return;
    audio_.set_motion(position, velocity, pitch, gain, moving);
    sound_.position = position;
    sound_.pitch = pitch;
}
void PreviewEffects::pause() noexcept {
    audio_.pause();
    for(auto& actor:vehicles_)actor->pause();
}
void PreviewEffects::clear() noexcept {
    vehicles_.clear();
    audio_.clear();
    sound_={};
    if(particle_pool_)particle_pool_->clear();
    particle_folders_.clear();
    emitters_.clear();
    animation_.reset();
    clip_={};
}
updater::Json PreviewEffects::status(const PreviewTime& time) const {
    using updater::Json;
    auto result=Json::Object();
    if(animation_){
        auto clip=Json::Object();
        clip.set("path",Json::String(clip_.animation));
        clip.set("frameCount",Json::Integer(animation_->frame_count()));
        clip.set("sourceFps",Json::Integer(animation_->source_fps()));
        clip.set("frame",Json::Number(animation_->frame(time)));
        result.set("animation",std::move(clip));
    }
    if(!emitters_.empty()){
        auto list=Json::Array();
        for(const auto& item:emitters_)list.push(Json::String(item.effect));
        result.set("emitters",std::move(list));
        result.set("particleTicks",Json::Integer(particles_?particles_->simulated_ticks():0));
    }
    const auto state=audio_.status();
    auto sound=Json::Object();
    sound.set("event",Json::String(state.event));
    sound.set("playing",Json::Bool(state.playing));
    sound.set("queued",Json::Bool(state.queued));
    sound.set("muted",Json::Bool(state.muted));
    sound.set("loop",Json::Bool(sound_.loop));
    sound.set("pitch",Json::Number(sound_.pitch));
    if (!state.event.empty()) sound.set("position", vector_json(sound_.position));
    result.set("sound",std::move(sound));
    return result;
}
void PreviewEffects::update(const PreviewTime& time, CameraState camera, void* native_camera) {
    if(particle_pool_)particle_pool_->update(time,native_camera);
    audio_.tick(camera,time);
    for(auto& actor:vehicles_)actor->audio_.tick(camera,time);
}
void PreviewEffects::draw_model(void* shader, const PreviewTime& time) const {
    if(animation_)animation_->draw(shader,time);
    for(auto& actor:vehicles_)actor->draw_model(shader,time);
}
void PreviewEffects::draw_particles() const {
    if(particle_pool_)particle_pool_->draw();
}
void PreviewEffects::draw_heat_particles(void* camera, const ParticleDepth& depth) const {
    if(particle_pool_ && camera && depth.texture && depth.width && depth.height)
        particle_pool_->draw(true, camera, depth);
}
}
