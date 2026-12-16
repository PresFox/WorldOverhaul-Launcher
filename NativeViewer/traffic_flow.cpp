#include "traffic_flow.h"

#include "vehicle_motion_path.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <map>
#include <numeric>
#include <set>
#include <stdexcept>
#include <string_view>
#include <tuple>
#include <utility>

namespace native_viewer {
namespace {
constexpr std::size_t max_users = 24;
constexpr std::size_t max_segments = 4096;
constexpr std::size_t max_comparisons = 2000000;
constexpr std::size_t max_contacts = 4096;
constexpr std::size_t max_raw_contacts = 32768;
constexpr std::size_t max_ticks = 6000;
constexpr double step = 0.1;
constexpr double tolerance = 1e-5;
constexpr double lane_width_tolerance = 0.3;
constexpr double lane_height_tolerance = 0.5;
constexpr double crossing_height_tolerance = 1.5;
constexpr double minimum_parallel_cosine = 0.998;
constexpr int nobody = -1;

using Segment = VehicleMotionPath::Segment;

struct Interval {
    double low{}, high{};
};

bool overlaps(Interval a, Interval b) {
    return std::min(a.high, b.high) > std::max(a.low, b.low) + tolerance;
}

bool touches(Interval span, double position) {
    return position >= span.low - tolerance && position <= span.high + tolerance;
}

struct Bounds {
    std::array<double, 3> low, high;

    explicit Bounds(const Segment& segment) {
        const auto [a,b] = std::pair{segment.start, segment.end};
        low = {std::min(a.x,b.x),std::min(a.y,b.y),std::min(a.z,b.z)};
        high = {std::max(a.x,b.x),std::max(a.y,b.y),std::max(a.z,b.z)};
    }

    void include(const Bounds& other) {
        for (std::size_t axis = 0; axis < low.size(); ++axis) {
            low[axis] = std::min(low[axis], other.low[axis]);
            high[axis] = std::max(high[axis], other.high[axis]);
        }
    }

    bool near(const Bounds& other) const {
        constexpr std::array padding{lane_width_tolerance, crossing_height_tolerance, lane_width_tolerance};
        for (std::size_t axis = 0; axis < low.size(); ++axis) {
            if (low[axis] > other.high[axis] + padding[axis] || other.low[axis] > high[axis] + padding[axis])
                return false;
        }
        return true;
    }
};

class RouteIndex {
public:
    explicit RouteIndex(std::span<const Segment> segments) : segments_(segments) {
        order_.resize(segments.size());
        std::iota(order_.begin(), order_.end(), std::size_t{});
        bounds_.reserve(segments.size());
        for (const auto& segment : segments) bounds_.emplace_back(segment);
        nodes_.reserve(segments.size() * 2);
        build(0, order_.size());
    }

    void find(const Bounds& bounds, const auto& visitor) const { find(0, bounds, visitor); }

private:
    struct Node {
        Bounds bounds;
        std::size_t begin, end, left{}, right{};
    };

    std::size_t build(std::size_t begin, std::size_t end) {
        auto bounds = bounds_[order_[begin]];
        for (auto i = begin + 1; i < end; ++i) bounds.include(bounds_[order_[i]]);
        const auto index = nodes_.size();
        nodes_.push_back({bounds, begin, end});
        if (end - begin <= 6) return index;

        std::size_t axis = 0;
        for (std::size_t candidate = 1; candidate < bounds.low.size(); ++candidate)
            if (bounds.high[candidate] - bounds.low[candidate] > bounds.high[axis] - bounds.low[axis]) axis = candidate;
        const auto middle = begin + (end - begin) / 2;
        const auto center = [&](std::size_t i) { return bounds_[i].low[axis] + bounds_[i].high[axis]; };
        std::nth_element(order_.begin() + begin, order_.begin() + middle, order_.begin() + end,
            [&](std::size_t a, std::size_t b) { return std::pair{center(a), a} < std::pair{center(b), b}; });
        const auto left = build(begin, middle);
        const auto right = build(middle, end);
        nodes_[index].left = left;
        nodes_[index].right = right;
        return index;
    }

    void find(std::size_t index, const Bounds& bounds, const auto& visitor) const {
        const auto& node = nodes_[index];
        if (!bounds.near(node.bounds)) return;
        if (node.left != 0) {
            find(node.left, bounds, visitor);
            find(node.right, bounds, visitor);
            return;
        }
        for (auto i = node.begin; i < node.end; ++i)
            if (bounds.near(bounds_[order_[i]])) visitor(segments_[order_[i]]);
    }

    std::span<const Segment> segments_;
    std::vector<std::size_t> order_;
    std::vector<Bounds> bounds_;
    std::vector<Node> nodes_;
};

struct Planar {
    double x{}, z{};
};

Planar difference(SceneVector to, SceneVector from) { return {double(to.x) - from.x, double(to.z) - from.z}; }
double dot(Planar a, Planar b) { return a.x*b.x + a.z*b.z; }
double cross(Planar a, Planar b) { return a.x*b.z - a.z*b.x; }

struct SharedLane {
    // a0 < a1. b0 and b1 match the respective a distances and may descend.
    double a0{}, a1{}, b0{}, b1{};
};

struct Junction {
    double a{}, b{};
    int owner{nobody};
};

struct RoutePair {
    std::size_t a{}, b{};
    std::vector<SharedLane> lanes;
    std::vector<Junction> junctions;
};

void find_contact(const Segment& a, const Segment& b, RoutePair& pair) {
    const auto along_a = difference(a.end, a.start);
    const auto along_b = difference(b.end, b.start);
    const auto between = difference(b.start, a.start);
    const double square_a = dot(along_a, along_a), square_b = dot(along_b, along_b);
    if (square_a <= tolerance * tolerance || square_b <= tolerance * tolerance) return;
    const double cosine = dot(along_a, along_b) / std::sqrt(square_a * square_b);
    const auto height_a = [&](double t) { return std::lerp(double(a.start.y), double(a.end.y), t); };
    const auto height_b = [&](double t) { return std::lerp(double(b.start.y), double(b.end.y), t); };
    const auto distance_a = [&](double t) { return std::lerp(a.start_distance, a.end_distance, t); };
    const auto distance_b = [&](double t) { return std::lerp(b.start_distance, b.end_distance, t); };

    if (std::abs(cosine) >= minimum_parallel_cosine) {
        const double t0 = dot(along_a, between) / square_a;
        const double t1 = t0 + dot(along_a, along_b) / square_a;
        const double low = std::max(0.0, std::min(t0, t1));
        const double high = std::min(1.0, std::max(t0, t1));
        if (distance_a(high) - distance_a(low) > tolerance) {
            const auto on_b = [&](double t) { return std::clamp((t - t0) / (t1 - t0), 0.0, 1.0); };
            const auto coincides = [&](double t) {
                const double u = on_b(t);
                return std::hypot(t*along_a.x - between.x - u*along_b.x, t*along_a.z - between.z - u*along_b.z)
                       <= lane_width_tolerance && std::abs(height_a(t) - height_b(u)) <= lane_height_tolerance;
            };
            if (coincides(low) && coincides(high)) {
                pair.lanes.push_back({distance_a(low), distance_a(high), distance_b(on_b(low)), distance_b(on_b(high))});
                return;
            }
        }
    }

    const double divisor = cross(along_a, along_b);
    if (std::abs(divisor) <= tolerance) return;
    const double t = cross(between, along_b) / divisor, u = cross(between, along_a) / divisor;
    if (t >= -tolerance && t <= 1 + tolerance && u >= -tolerance && u <= 1 + tolerance &&
        std::abs(height_a(t) - height_b(u)) <= crossing_height_tolerance) {
        pair.junctions.push_back({distance_a(std::clamp(t, 0.0, 1.0)), distance_b(std::clamp(u, 0.0, 1.0))});
    }
}

double along(double distance, double from, double to, double start, double end) {
    return std::lerp(start, end, (distance - from) / (to - from));
}

void charge_comparison(std::size_t& comparisons) {
    if (++comparisons > max_comparisons)
        throw std::invalid_argument("Traffic paths exceed the geometry comparison budget");
}

void consolidate(RoutePair& pair, std::size_t& comparisons) {
    auto& lanes = pair.lanes;
    std::sort(lanes.begin(), lanes.end(), [](const auto& a, const auto& b) {
        return std::pair{a.a0,a.b0} < std::pair{b.a0,b.b0};
    });
    std::size_t count = 0;
    for (const auto lane : lanes) {
        if (count != 0) {
            auto& previous = lanes[count - 1];
            const bool same_direction = (lane.b1 > lane.b0) == (previous.b1 > previous.b0);
            const bool connected = lane.a0 <= previous.a1 + tolerance &&
                std::abs(along(lane.a0, previous.a0, previous.a1, previous.b0, previous.b1) - lane.b0) <= tolerance &&
                std::abs((lane.b1 - lane.b0) / (lane.a1 - lane.a0) -
                         (previous.b1 - previous.b0) / (previous.a1 - previous.a0)) <= tolerance;
            if (same_direction && connected) {
                if (lane.a1 > previous.a1) {
                    previous.a1 = lane.a1;
                    previous.b1 = lane.b1;
                }
                continue;
            }
        }
        lanes[count++] = lane;
    }
    lanes.resize(count);

    auto& junctions = pair.junctions;
    // Coincident lanes generate intersection hits at their intermediate
    // vertices as well. Keep the entry of a shared lane as a merge reservation.
    std::erase_if(junctions, [&](const Junction& crossing) {
        return std::any_of(lanes.begin(), lanes.end(), [&](const SharedLane& lane) {
            charge_comparison(comparisons);
            return touches({lane.a0, lane.a1}, crossing.a) &&
                   std::abs(along(crossing.a, lane.a0, lane.a1, lane.b0, lane.b1) - crossing.b) <= lane_width_tolerance;
        });
    });
    for (const auto& lane : lanes) {
        if (lane.b1 <= lane.b0 || lane.a0 <= tolerance || lane.b0 <= tolerance) continue;
        const bool continuation = std::any_of(lanes.begin(), lanes.end(), [&](const SharedLane& prior) {
            charge_comparison(comparisons);
            return prior.a0 < lane.a0 && std::abs(prior.a1 - lane.a0) <= lane_width_tolerance &&
                   std::abs(prior.b1 - lane.b0) <= lane_width_tolerance;
        });
        if (!continuation) junctions.push_back({lane.a0, lane.b0});
    }
    std::sort(junctions.begin(), junctions.end(), [](const auto& a, const auto& b) {
        return std::pair{a.a,a.b} < std::pair{b.a,b.b};
    });
    junctions.erase(std::unique(junctions.begin(), junctions.end(), [](const auto& a, const auto& b) {
        return std::abs(a.a - b.a) <= lane_width_tolerance && std::abs(a.b - b.b) <= lane_width_tolerance;
    }), junctions.end());
}

struct State {
    double distance{}, speed{};
    int waiting{nobody};
};

Interval footprint(const TrafficLaneUser& user, const State& state) {
    return {state.distance - user.rear, state.distance + user.front};
}

Interval project_footprint(const SharedLane& lane, Interval vehicle) {
    const Interval occupied{std::max(vehicle.low, std::min(lane.b0, lane.b1)),
                            std::min(vehicle.high, std::max(lane.b0, lane.b1))};
    if (occupied.low > occupied.high) return {1, 0};
    const double one = along(occupied.low, lane.b0, lane.b1, lane.a0, lane.a1);
    const double two = along(occupied.high, lane.b0, lane.b1, lane.a0, lane.a1);
    return {std::min(one,two), std::max(one,two)};
}

SharedLane opposite_view(const SharedLane& lane) {
    if (lane.b0 < lane.b1) return {lane.b0, lane.b1, lane.a0, lane.a1};
    return {lane.b1, lane.b0, lane.a1, lane.a0};
}

struct Limit {
    double distance;
    int blocker{nobody};

    void reduce(double candidate, std::size_t index) {
        if (candidate < distance) {
            distance = candidate;
            blocker = static_cast<int>(index);
        }
    }
};

void follow(Limit& limit, const TrafficLaneUser& user, Interval own, Interval other, const SharedLane& lane,
            std::size_t other_index) {
    const auto projected = project_footprint(lane, other);
    if (projected.low > projected.high || own.low >= projected.high || own.high > lane.a1) return;
    const double clearance = user.railway ? 4.0 : 1.5;
    // On a single bidirectional track both noses can approach during this
    // step. Limit each to its own half of the distance between them.
    const double safe_front = lane.b1 < lane.b0
        ? std::midpoint(own.high, projected.low - clearance)
        : projected.low - clearance;
    limit.reduce(safe_front - user.front, other_index);
}

double stop_distance(double speed, double braking) { return speed * speed / (2 * braking); }

void reserve(Junction& junction, const RoutePair& pair, std::span<const TrafficLaneUser> users,
             std::span<const State> states, std::span<Limit> limits) {
    const auto& a = users[pair.a];
    const auto& b = users[pair.b];
    const auto& state_a = states[pair.a];
    const auto& state_b = states[pair.b];
    const auto occupied_a = footprint(a, state_a), occupied_b = footprint(b, state_b);
    const double zone_a = a.railway ? 3.0 : 2.0, zone_b = b.railway ? 3.0 : 2.0;
    if (occupied_a.low > junction.a + zone_a || occupied_b.low > junction.b + zone_b) return;

    const double entry_a = junction.a - zone_a, entry_b = junction.b - zone_b;
    const double approach_a = entry_a - occupied_a.high, approach_b = entry_b - occupied_b.high;
    const auto can_reach = [](const TrafficLaneUser& user, Interval occupied, double crossing) {
        return touches(occupied, crossing) || (user.speed > 0 && user.path->length() >= crossing);
    };
    const bool inside_a = touches(occupied_a, junction.a), inside_b = touches(occupied_b, junction.b);
    if (!can_reach(a, occupied_a, junction.a) || !can_reach(b, occupied_b, junction.b)) return;
    if (junction.owner == nobody) {
        const auto nearby = [](const TrafficLaneUser& user, const State& state, double approach) {
            return approach <= 4.0 + 2.0 * user.speed + stop_distance(state.speed, user.braking);
        };
        if (!nearby(a, state_a, approach_a) && !nearby(b, state_b, approach_b)) return;
        const double eta_a = approach_a / std::max(1.0, a.speed), eta_b = approach_b / std::max(1.0, b.speed);
        const auto priority_a = std::tuple{!inside_a, eta_a, !a.railway, std::string_view(a.id)};
        const auto priority_b = std::tuple{!inside_b, eta_b, !b.railway, std::string_view(b.id)};
        junction.owner = priority_a <= priority_b ? static_cast<int>(pair.a) : static_cast<int>(pair.b);
    }
    if (junction.owner == static_cast<int>(pair.a)) limits[pair.b].reduce(entry_b - b.front, pair.a);
    else limits[pair.a].reduce(entry_a - a.front, pair.b);
}

State advance(const TrafficLaneUser& user, const State& state, Limit limit) {
    if (user.speed == 0) return {state.distance};
    const double room = std::max(0.0, limit.distance - state.distance);
    if (room == 0) return {state.distance, 0, limit.blocker};
    if (room <= tolerance) return {limit.distance, 0, limit.blocker};

    const double desired = std::min(user.speed, state.speed + user.acceleration * step);
    // Bound end-of-step speed so this step's travel plus subsequent braking
    // distance fits before the obstacle, even if it stays still.
    const double half_brake_step = user.braking * step * 0.5;
    const double available = room - state.speed * step * 0.5;
    const double radicand = half_brake_step * half_brake_step + 2 * user.braking * available;
    const double safe_speed = std::max(0.0, std::sqrt(std::max(0.0, radicand)) - half_brake_step);
    const double speed = std::min(desired, safe_speed);
    const double travel = (state.speed + speed) * step * 0.5;
    if (room - travel <= tolerance) return {limit.distance, 0, limit.blocker};
    return {state.distance + travel, speed, safe_speed < desired ? limit.blocker : nobody};
}

void validate_user(TrafficLaneUser& user) {
    const auto within = [](double number, double maximum) { return number >= 0 && number <= maximum; };
    if (!user.path || user.id.empty() || user.id.size() > 128 ||
        !within(user.speed, 500) || !within(user.acceleration, 10000) || !within(user.braking, 10000))
        throw std::invalid_argument("Invalid traffic vehicle or driving limits");
    const double length = user.path->length();
    if (!within(length, 10000000) || user.path->segments().size() > max_segments ||
        !within(user.rear, length) || !within(user.front, length) || !within(user.offset, length) ||
        user.rear + user.offset > length - user.front)
        throw std::invalid_argument("Traffic vehicle " + user.id + " does not fit its path and starting offset");
    if (user.acceleration == 0) user.acceleration = user.railway ? 0.6 : 2.0;
    if (user.braking == 0) user.braking = user.railway ? 0.9 : 3.0;
}
}

struct TrafficFlow::Impl {
    std::vector<TrafficLaneUser> users;
    std::vector<State> samples;
    std::array<double, max_users> durations{};

    explicit Impl(std::vector<TrafficLaneUser> input) : users(std::move(input)) {
        if (users.size() > max_users) throw std::invalid_argument("Traffic preview supports at most 24 vehicles");
        if (users.empty()) return;

        std::set<std::string> ids;
        std::map<const VehicleMotionPath*, RouteIndex> indexes;
        std::array<State, max_users> current{}, next{};
        for (std::size_t i = 0; i < users.size(); ++i) {
            auto& user = users[i];
            validate_user(user);
            if (!ids.insert(user.id).second) throw std::invalid_argument("Traffic vehicle IDs must be unique");
            indexes.try_emplace(user.path.get(), user.path->segments());
            current[i].distance = user.rear + user.offset;
        }

        std::vector<RoutePair> pairs;
        std::size_t comparisons = 0, contacts = 0;
        for (std::size_t i = 0; i < users.size(); ++i) {
            for (std::size_t j = i + 1; j < users.size(); ++j) {
                const auto& a = users[i];
                const auto& b = users[j];
                RoutePair pair{i,j,{},{}};
                if (a.path == b.path) {
                    pair.lanes.push_back({0, a.path->length(), 0, b.path->length()});
                } else {
                    const auto& index = indexes.at(b.path.get());
                    for (const auto& segment : a.path->segments()) {
                        index.find(Bounds(segment), [&](const Segment& other) {
                            charge_comparison(comparisons);
                            if (pair.lanes.size() + pair.junctions.size() >= max_raw_contacts)
                                throw std::invalid_argument("Traffic paths exceed the geometry comparison budget");
                            find_contact(segment, other, pair);
                        });
                    }
                    consolidate(pair, comparisons);
                }
                contacts += pair.lanes.size() + pair.junctions.size();
                if (contacts > max_contacts) throw std::invalid_argument("Traffic paths contain too many shared sections and junctions");
                const auto occupied_a = footprint(a, current[i]), occupied_b = footprint(b, current[j]);
                const bool lane_overlap = std::any_of(pair.lanes.begin(), pair.lanes.end(), [&](const auto& lane) {
                    return overlaps(occupied_a, project_footprint(lane, occupied_b));
                });
                const bool junction_overlap = std::any_of(pair.junctions.begin(), pair.junctions.end(), [&](const auto& junction) {
                    return touches(occupied_a, junction.a) && touches(occupied_b, junction.b);
                });
                if (lane_overlap || junction_overlap)
                    throw std::invalid_argument("Traffic vehicles " + a.id + " and " + b.id + " start overlapped");
                if (!pair.lanes.empty() || !pair.junctions.empty()) pairs.push_back(std::move(pair));
            }
        }

        samples.reserve((max_ticks + 1) * users.size());
        samples.insert(samples.end(), current.begin(), current.begin() + users.size());
        std::array<Limit, max_users> limits{};
        for (std::size_t tick = 0; tick < max_ticks; ++tick) {
            for (std::size_t i = 0; i < users.size(); ++i) limits[i] = {users[i].path->length() - users[i].front};
            for (auto& pair : pairs) {
                const auto a = footprint(users[pair.a], current[pair.a]);
                const auto b = footprint(users[pair.b], current[pair.b]);
                for (const auto& lane : pair.lanes) {
                    follow(limits[pair.a], users[pair.a], a, b, lane, pair.b);
                    follow(limits[pair.b], users[pair.b], b, a, opposite_view(lane), pair.a);
                }
                for (auto& junction : pair.junctions) reserve(junction, pair, users, current, limits);
            }
            bool progressing = false;
            for (std::size_t i = 0; i < users.size(); ++i) {
                next[i] = advance(users[i], current[i], limits[i]);
                if (next[i].distance > current[i].distance || next[i].speed > 0 || current[i].speed > 0) {
                    durations[i] = (tick + 1) * step;
                    progressing = true;
                }
            }
            samples.insert(samples.end(), next.begin(), next.begin() + users.size());
            if (!progressing) break;
            current = next;
        }
    }
};

TrafficFlow::TrafficFlow(std::vector<TrafficLaneUser> users) : impl_(std::make_unique<Impl>(std::move(users))) {}
TrafficFlow::~TrafficFlow() = default;

double TrafficFlow::duration(std::size_t index) const {
    if(index>=impl_->users.size())throw std::invalid_argument("Invalid traffic vehicle index");
    return impl_->durations[index];
}

TrafficSample TrafficFlow::sample(std::size_t index, double seconds) const {
    const auto& data = *impl_;
    const auto count = data.users.size();
    if (index >= count || !std::isfinite(seconds)) throw std::invalid_argument("Invalid traffic sample index or time");
    const auto last_tick = data.samples.size() / count - 1;
    const double tick = std::clamp(seconds / step, 0.0, static_cast<double>(last_tick));
    const auto lower = static_cast<std::size_t>(tick);
    const auto upper = std::min(lower + 1, last_tick);
    const auto& a = data.samples[lower * count + index];
    const auto& b = data.samples[upper * count + index];
    const double fraction = tick - static_cast<double>(lower);
    return {std::lerp(a.distance, b.distance, fraction),
            seconds > last_tick * step ? 0.0 : std::lerp(a.speed, b.speed, fraction),
            a.waiting == nobody ? std::string{} : data.users[a.waiting].id};
}
}
