#ifndef JANITOR_CRT_GEOMETRY
#define JANITOR_CRT_GEOMETRY
float _JanitorCrtCurvature;

float2 JanitorCrtUv(float2 uv)
{
    float2 position = uv * 2.0 - 1.0;
    float2 squared = position * position;
    // Keep the bowed interior, then bring the image perimeter to the viewport boundary.
    float2 bend = squared.yx * 1.38 + squared * 0.38;
    float2 perimeterBend = squared.yx * 1.38 + 0.38;
    position *= 1.0 + _JanitorCrtCurvature * (bend - perimeterBend * squared * abs(position));
    return position * 0.5 + 0.5;
}

#endif
