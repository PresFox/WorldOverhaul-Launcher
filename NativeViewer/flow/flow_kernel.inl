// The body of the water calculation, for one width of number. The including file defines Lanes with load, store and the operators.
//
// The rule (Bates 2010, de Almeida 2012): the flow through a face follows its own old value, the slope of the surface over it, and the rubbing of
// the water over the bed (Manning).

template <class L>
static inline L FaceFlow(const L bedHere, const L bedThere, const L depthHere, const L depthThere, const L old, const L before, const L after,
                         const Constants& k) {
    const L here = bedHere + depthHere, there = bedThere + depthThere;
    const L deep = Max(here, there) - Max(bedHere, bedThere);
    const L flowing = Greater(deep, L(k.leastDepth));
    const L water = Max(deep, L(k.leastDepth));
    const L push = Min(water, L(k.waveDepth)) * L(k.gravityStep) * (there - here);
    const L smooth = old * L(k.ownPart) + (before + after) * L(k.sidePart);
    const L rub = L(1.0f) + L(k.frictionStep) * Abs(old) / (water * water * CubeRoot(water));
    L flow = (smooth - push) / rub;
    const L wave = water * SquareRoot(water * L(9.81f));       // no faster than its own waves
    flow = Min(flow, Min(wave, depthHere * L(k.outflowSpeed)));
    flow = Max(flow, L(0.0f) - Min(wave, depthThere * L(k.outflowSpeed)));
    return And(flow, flowing);
}

template <class L>
static void Flows(const FlowInput& in, const Constants& k, float* const flowX, float* const flowZ) {
    for (int row = 0; row < Side; ++row) {
        const float* const bed = in.bed + row * Stride;
        const float* const depth = in.depth + row * Stride;
        const float* const oldX = in.oldX + row * Stride + 1;
        const float* const oldZ = in.oldZ + (row + 1) * Side;
        for (int column = 0; column < Side; column += L::Width) {
            const L bedHere = L::Load(bed + column), depthHere = L::Load(depth + column);
            FaceFlow(bedHere, L::Load(bed + column + 1), depthHere, L::Load(depth + column + 1), L::Load(oldX + column), L::Load(oldX + column - 1),
                     L::Load(oldX + column + 1), k).Store(flowX + row * Side + column);
            FaceFlow(bedHere, L::Load(bed + Stride + column), depthHere, L::Load(depth + Stride + column), L::Load(oldZ + column),
                     L::Load(oldZ - Side + column), L::Load(oldZ + Side + column), k).Store(flowZ + row * Side + column);
        }
    }
}

template <class L>
static void Depths(const float* const flowX, const float* const flowZ, const float* const westX, const float* const northZ, const float depthStep,
                   float* const depth) {
    alignas(32) float west[Side];
    for (int row = 0; row < Side; ++row) {
        const float* const x = flowX + row * Side;
        const float* const z = flowZ + row * Side;
        const float* const north = row == 0 ? northZ : z - Side;
        west[0] = westX[row];
        for (int column = 1; column < Side; ++column) west[column] = x[column - 1];
        for (int column = 0; column < Side; column += L::Width) {
            const L gain = L::Load(west + column) - L::Load(x + column) + L::Load(north + column) - L::Load(z + column);
            float* const here = depth + row * Side + column;
            Max(L(0.0f), L::Load(here) + gain * L(depthStep)).Store(here);
        }
    }
}
