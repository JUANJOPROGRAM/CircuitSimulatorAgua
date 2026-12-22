// Sombreado del prototipo (adaptado del proyecto del mando): materiales fisicos (GGX), luces de estudio, sombra
// proyectada, halo de los LED y, nuevo aqui, piezas translucidas (agua, acrilico, cono del sensor) y piso.

cbuffer Frame : register(b0)
{
    row_major float4x4 ViewProjection;
    row_major float4x4 LightProjection;
    float4 Eye;
    float4 Key; // direccion hacia la luz principal
    float4 Corte; // plano de la vista en corte: se descarta lo que queda delante (dot > 0)
};

cbuffer Object : register(b1)
{
    row_major float4x4 World;
    float4 Albedo;    // rgb lineal, a = rugosidad
    float4 Emissive;  // rgb lineal, a = intensidad de la textura de luz
    float4 Highlight; // rgb lineal, a = 1 si hay textura de superficie
    float4 Glass;     // boton transparente: x = radio (0 = opaco), y = fondo, z = techo, w = luz (0 apagada, 1 encendida)
    float4 Extra;     // x = tiempo (s), y = 1 si es agua (superficie con ondas), z = opacidad, w = radio del piso (0 = no es piso)
    float4 Flags;     // x = 1 si la pieza se corta en la vista en corte
};

cbuffer Post : register(b2)
{
    float4 Step;   // xy = paso del desenfoque
    float4 Shadow; // centro (xy) y radios (zw) de la sombra del suelo, en coordenadas de textura
};

Texture2D SurfaceMap : register(t0);
Texture2D GlowMap : register(t1);
Texture2D ShadowMap : register(t2);
SamplerState Smooth : register(s0);
SamplerComparisonState Compare : register(s1);

struct Input { float3 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD; };
struct Varying { float4 clip : SV_Position; float3 world : WORLD; float3 normal : NORMAL; float2 uv : TEXCOORD; };

Varying SceneVS(Input input)
{
    Varying o;
    float4 world = mul(float4(input.position, 1), World);
    o.world = world.xyz;
    o.clip = mul(world, ViewProjection);
    o.normal = mul(input.normal, (float3x3)World);
    o.uv = input.uv;
    return o;
}

float4 ShadowVS(Input input) : SV_Position
{
    return mul(mul(float4(input.position, 1), World), LightProjection);
}

float Panel(float3 d, float3 center, float3 up, float2 size, float blur)
{
    float3 axis = normalize(center);
    float along = dot(d, axis);
    if (along < .02) return 0;
    float3 right = normalize(cross(up, axis));
    float3 vertical = cross(axis, right);
    float2 p = abs(float2(dot(d, right), dot(d, vertical)) / along);
    float2 edge = 1 - smoothstep(size - blur, size + blur, p);
    return edge.x * edge.y;
}

// Estudio fotografico: techo luminoso, dos tiras laterales y un contraluz rojo.
float3 Studio(float3 d, float roughness)
{
    float blur = .06 + roughness * .9;
    float dim = 1 / (1 + roughness * 2.2);
    float3 light = lerp(float3(.012, .013, .016), float3(.075, .080, .092), smoothstep(-.9, 1, d.y));
    light += Panel(d, float3(-.1, 1, .55), float3(0, 0, 1), float2(1.1, .30), blur) * float3(1.0, 1.0, 1.04) * 2.6 * dim;
    light += Panel(d, float3(-1, .25, .30), float3(0, 1, 0), float2(.16, .9), blur) * float3(.80, .90, 1.0) * 1.5 * dim;
    light += Panel(d, float3(1, .10, .05), float3(0, 1, 0), float2(.14, .8), blur) * float3(1.0, .26, .30) * 1.5 * dim;
    return light;
}

float ShadowAt(float3 world, float3 normal)
{
    // Donde la luz solo roza, la sombra se funde con la de la propia forma: asi no salen escalones.
    float facing = dot(normal, Key.xyz);
    float4 p = mul(float4(world + normal * lerp(.035, .012, saturate(facing)), 1), LightProjection);
    float2 uv = p.xy * float2(.5, -.5) + .5;
    float sum = 0;
    [unroll] for (int y = -2; y <= 2; y++)
        [unroll] for (int x = -2; x <= 2; x++)
            sum += ShadowMap.SampleCmpLevelZero(Compare, uv + float2(x, y) * 2.4 / 2048, p.z - .0015);
    return sum / 25 * smoothstep(.02, .35, facing);
}

float3 Light(float3 n, float3 v, float3 l, float3 color, float3 albedo, float roughness)
{
    float nl = saturate(dot(n, l));
    float3 h = normalize(l + v);
    float nv = saturate(dot(n, v)) + 1e-4, nh = saturate(dot(n, h)), vh = saturate(dot(v, h));
    float a = roughness * roughness, a2 = a * a;
    float q = nh * nh * (a2 - 1) + 1;
    float d = a2 / (3.14159 * q * q);
    float k = (roughness + 1) * (roughness + 1) / 8;
    float g = 1 / ((nv * (1 - k) + k) * (nl * (1 - k) + k) * 4);
    float f = .04 + .96 * pow(abs(1 - vh), 5);
    return (albedo / 3.14159 + d * g * f) * color * nl;
}

// Lo que se ve dentro de un boton transparente: el rayo se dobla al entrar, rebota en la pared y llega al grabado del fondo.
float3 Inside(float3 world, float3 n, float3 v, float3 tint)
{
    float3x3 turn = (float3x3)World;
    float radius = Glass.x;
    float3 p = mul(turn, world - World[3].xyz);
    float3 d = mul(turn, refract(-v, n, 1 / 1.5));
    float outside = length(p.xy) / (radius * .995);
    if (outside > 1) p.xy /= outside;

    float lod = max(0, log2(length(fwidth(world)) * 512 / (2 * radius)) - .5);
    float strength = 1;
    float3 color = 0;
    [loop] for (int i = 0; i < 5; i++)
    {
        float a = max(dot(d.xy, d.xy), 1e-6), b = dot(p.xy, d.xy), c = dot(p.xy, p.xy) - radius * radius;
        float wall = (sqrt(max(b * b - a * c, 0)) - b) / a;
        float bottom = d.z < -1e-4 ? (Glass.y - p.z) / d.z : 1e6;
        float top = d.z > 1e-4 ? (Glass.z - p.z) / d.z : 1e6;
        if (bottom <= min(wall, top))
        {
            p += d * max(bottom, 0);
            float2 uv = float2(.5, .5) + p.xy * float2(1, -1) / (2 * radius);
            float4 mark = GlowMap.SampleLevel(Smooth, uv, lod);
            float engraved = smoothstep(.35, .85, mark.a);
            color += strength * (pow(abs(mark.rgb), 1.6) * Emissive.a + engraved * (length(p.xy) > radius * .8 ? .3 : 1) * (1 - Glass.w) * float3(.23, .235, .25) + tint * .035 * Glass.w + .004);
            break;
        }
        p += d * max(min(wall, top), 0);
        if (wall < top)
        {
            // La pared reparte el color de la luz, mas cerca del fondo.
            float depth = saturate((Glass.z - p.z) / (Glass.z - Glass.y));
            color += strength * (tint * Glass.w * (.05 + .38 * depth * depth) + .006);
            d.xy = reflect(d.xy, p.xy / radius);
            p.xy *= .999;
            strength *= .72;
        }
        else { d.z = -d.z; strength *= .6; }
    }
    return color;
}

float4 ScenePS(Varying input, bool front : SV_IsFrontFace) : SV_Target
{
    float3 n = normalize(input.normal);
    float3 v = normalize(Eye.xyz - input.world);
    // Las caras traseras de las piezas translucidas tambien se iluminan (se ve el interior del tanque).
    if (Flags.x > 0 && dot(float4(input.world, 1), Corte) > 0) discard;
    if (!front && Extra.z < .999) n = -n;
    float opacity = Extra.z;

    // Piso: solo recibe la sombra y se funde con el fondo hacia el borde.
    if (Extra.w > 0)
    {
        float r = length(input.world - World[3].xyz) / Extra.w;
        float lit = ShadowAt(input.world, normalize(input.normal));
        float fade = 1 - smoothstep(.35, 1, r);
        float3 floorColor = Albedo.rgb * (.35 + .65 * lit);
        return float4(floorColor * fade, fade);
    }

    // Superficie del agua: ondas suaves que se mueven con el tiempo.
    if (Extra.y > 0 && n.y > .9)
    {
        float t = Extra.x;
        float2 p = input.world.xz * 9;
        float2 wave = float2(cos(p.x + t * 1.7) + .6 * cos(p.x * .7 + p.y * 1.3 - t * 1.1), sin(p.y * 1.1 - t * 1.4) + .5 * sin(p.x * .9 - p.y * .6 + t * .8));
        n = normalize(n + float3(wave.x, 0, wave.y) * .045);
    }
    float3 map = SurfaceMap.Sample(Smooth, input.uv).rgb;
    float4 glow = GlowMap.Sample(Smooth, input.uv);
    float3 albedo = Albedo.rgb;
    float roughness = Albedo.a;

    // El relieve (costuras, trama de las empunaduras) sale del propio dibujo.
    float height = dot(map, .333) * .013 * Highlight.a;
    float3 px = ddx(input.world), py = ddy(input.world);
    float3 r1 = cross(py, n), r2 = cross(n, px);
    float area = dot(px, r1);
    float3 slope = sign(area) * (ddx(height) * r1 + ddy(height) * r2);
    float3 change = fwidth(n);
    if (Highlight.a > 0)
    {
        n = normalize(abs(area) * n - slope + n * 1e-9);
        albedo = pow(abs(map), 2.2);
    }

    // Sin esto, los cantos muy curvos parpadean al girar.
    roughness = saturate(max(roughness, sqrt(dot(change, change)) * .35));

    float3 inside = 0;
    if (Glass.x > 0)
    {
        inside = Inside(input.world, n, v, albedo);
        albedo = 0;
    }

    float shadow = ShadowAt(input.world, normalize(input.normal));
    float3 color = Light(n, v, Key.xyz, float3(1, .98, .95) * 3.9 * shadow, albedo, roughness);
    color += Light(n, v, normalize(float3(.9, .15, .55)), float3(.62, .66, .78) * 1.1, albedo, roughness);
    color += Light(n, v, normalize(float3(-.5, -.5, .8)), float3(.6, .65, .8) * .40, albedo, roughness);

    float nv = saturate(dot(n, v));
    float3 ambient = lerp(float3(.24, .245, .27), float3(.62, .63, .67), n.y * .5 + .5);
    color += albedo * ambient;
    float4 c = roughness * float4(-1, -.0275, -.572, .022) + float4(1, .0425, 1.04, -.04);
    float a = min(c.x * c.x, exp2(-9.28 * nv)) * c.x + c.y;
    float reflectance = .04 * (-1.04 * a + c.z) + 1.04 * a + c.w;
    color += Studio(reflect(-v, n), roughness) * reflectance * lerp(.55, 1, shadow);

    color += Glass.x > 0 ? inside : pow(abs(glow.rgb), 1.6) * Emissive.a + Emissive.rgb;
    float rim = (1 - nv) * (1 - nv);
    color += Highlight.rgb * (.30 + .55 * saturate(n.y * .5 + .6) + .9 * rim);
    // Agua y acrilico: el borde refleja mas (Fresnel) y por eso se ve mas opaco.
    if (opacity < .999) opacity = saturate(opacity + (1 - opacity) * pow(1 - nv, 4) * .6);
    color = (front || opacity < .999) ? color : float3(.002, .002, .003);
    // Salida con alfa premultiplicado: la mezcla es One, InvSrcAlpha.
    return float4(color * opacity, opacity);
}

struct Screen { float4 clip : SV_Position; float2 uv : TEXCOORD; };

Screen ScreenVS(uint id : SV_VertexID)
{
    Screen o;
    o.uv = float2((id << 1) & 2, id & 2);
    o.clip = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float4 BrightPS(Screen input) : SV_Target
{
    float3 c = 0;
    [unroll] for (int y = 0; y < 2; y++)
        [unroll] for (int x = 0; x < 2; x++)
            c += min(SurfaceMap.SampleLevel(Smooth, input.uv + (float2(x, y) * 2 - 1) * Step.xy, 0).rgb, 6);
    c /= 4;
    float peak = max(c.r, max(c.g, c.b));
    return float4(c * smoothstep(.9, 1.6, peak), 1);
}

float4 BlurPS(Screen input) : SV_Target
{
    float3 sum = 0;
    float total = 0;
    [unroll] for (int i = -10; i <= 10; i++)
    {
        float w = exp(-i * i / 38.0);
        sum += SurfaceMap.SampleLevel(Smooth, input.uv + Step.xy * i, 0).rgb * w;
        total += w;
    }
    return float4(sum / total, 1);
}

float3 Develop(float3 c)
{
    c = saturate(c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14));
    return pow(abs(c), 1 / 2.2);
}

float4 FinishPS(Screen input) : SV_Target
{
    float4 scene = SurfaceMap.SampleLevel(Smooth, input.uv, 0);
    float3 halo = GlowMap.SampleLevel(Smooth, input.uv, 0).rgb * .24;
    float2 ground = (input.uv - Shadow.xy) / Shadow.zw;
    float far = length(ground);
    float alpha = scene.a + (1 - scene.a) * .62 * exp(-3.2 * far * far) * (1 - smoothstep(.6, 1.5, far));
    float3 color = Develop(scene.rgb / max(scene.a, 1e-3) + halo) * scene.a + Develop(halo) * (1 - scene.a);
    // Fondo propio: WinUI no deja ver a traves del panel 3D lo que la interfaz pinta detras.
    float glowing = 1 - smoothstep(0, .78, length((input.uv - float2(.5, .46)) * float2(1, 1.1)));
    color += lerp(float3(.043, .047, .057), float3(.158, .168, .196), glowing * glowing) * (1 - alpha);
    // Ruido minimo contra las bandas en los degradados oscuros.
    float noise = frac(sin(dot(input.clip.xy, float2(12.9898, 78.233))) * 43758.5453) - .5;
    return float4(saturate(color + noise / 255), 1);
}
