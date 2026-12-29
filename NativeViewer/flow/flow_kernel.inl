// The body of the water calculation, for one width of number. The including file defines Lanes with load, store and the operators.
//
// The rule (Bates 2010, de Almeida 2012): the flow through a face follows its own old value, the slope of the surface over it, and the rubbing of
// the water over the bed (Manning).

template <class L>
static inline L FaceFlow(const L bedHere, const L bedThere, const L depthHere, const L depthThere, const L old, const L before,
                         const L after, const L mean, const Constants& k) {
    const L here = bedHere + depthHere, there = bedThere + depthThere;
    const L deep = Max(here, there) - Max(bedHere, bedThere);
    const L flowing = Greater(deep, L(k.leastDepth));
    const L water = Max(deep, L(k.leastDepth));
    const L push = Min(water, L(k.waveDepth)) * L(k.gravityStep) * (there - here);
    // The push of deep water is cut, so everything that brakes it is cut by the same part. It only answers slower and comes to rest at the right height.
    const L part = L(k.waveDepth) / Max(water, L(k.waveDepth));
    const L smooth = old + (before + after - old - old) * L(k.sidePart) * part;
    const L rub = L(1.0f) + L(k.frictionStep) * Abs(old) * part / (water * water * CubeRoot(water));
    // A steady stream is its own mean and feels nothing of this. It brakes a wave that runs to and fro in a long pool, which would go on for days.
    const L swing = (old - mean) * L(k.swingStep);
    L flow = (smooth - push - swing) / rub;
    const L wave = water * SquareRoot(water * L(9.81f));       // no faster than its own waves
    flow = Min(flow, Min(wave, depthHere * L(k.outflowSpeed)));
    flow = Max(flow, L(0.0f) - Min(wave, depthThere * L(k.outflowSpeed)));
    return And(flow, flowing);
}

template <class L>
static void Flows(const FlowInput& in, const Constants& k, float* const flowX, float* const flowZ, float* const meanX, float* const meanZ) {
    const L part = L(k.meanStep);
    for (int row = 0; row < Side; ++row) {
        const float* const bed = in.bed + row * Stride;
        const float* const depth = in.depth + row * Stride;
        const float* const oldX = in.oldX + row * Stride + 1;
        const float* const oldZ = in.oldZ + (row + 1) * Side;
        for (int column = 0; column < Side; column += L::Width) {
            const L bedHere = L::Load(bed + column), depthHere = L::Load(depth + column);
            const int i = row * Side + column;
            const L x = L::Load(oldX + column), z = L::Load(oldZ + column);
            const L steadyX = L::Load(meanX + i), steadyZ = L::Load(meanZ + i);
            FaceFlow(bedHere, L::Load(bed + column + 1), depthHere, L::Load(depth + column + 1), x, L::Load(oldX + column - 1),
                     L::Load(oldX + column + 1), steadyX, k).Store(flowX + i);
            FaceFlow(bedHere, L::Load(bed + Stride + column), depthHere, L::Load(depth + Stride + column), z,
                     L::Load(oldZ - Side + column), L::Load(oldZ + Side + column), steadyZ, k).Store(flowZ + i);
            (steadyX + (x - steadyX) * part).Store(meanX + i);
            (steadyZ + (z - steadyZ) * part).Store(meanZ + i);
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
