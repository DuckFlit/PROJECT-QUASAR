[Group("Wind"), Range(0.0, 10.0)] float WindSpeed = 1.5;

float3 TarpOffset( float3 p, float t )
{
    float widthNorm = saturate( abs( p.y ) / max( SpanWidth, 1.0 ) );
    float arch = 1.0 - widthNorm * widthNorm;

    float phase = t * WindSpeed;

    float wave = sin( p.x * WaveFrequency + p.z * WaveFrequency + phase ) * 0.7
               + cos( p.y * WaveFrequency * 1.4 - phase * 0.8 ) * 0.3;

    // вторая октава — мелкая рябь ткани, гаснет к закреплённым краям
    wave += sin( p.x * WaveFrequency * 3.3 - phase * 2.1 ) * 0.18 * arch;

    float dirLen = length( WindDir );
    float3 dir = dirLen > 0.0001 ? (WindDir / dirLen) : float3( -1.0, 0.0, 0.0 );

    float3 o = dir * (wave * WindStrength * arch);
    o.z -= arch * SagAmount;
    return o;
}

public float3 Displace( VertexSurfaceInput i )
{
    float t = /* Time.Now / i.Time / g_flTime — что даёт ваш API */ 0.0;
    return TarpOffset( i.Position, t );   // либо i.Position + TarpOffset(...)
}