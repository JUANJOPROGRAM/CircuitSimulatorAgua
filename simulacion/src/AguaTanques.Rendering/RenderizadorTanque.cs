using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DXGI.AlphaMode;
using FillMode = Vortice.Direct3D11.FillMode;
using InputElementDescription = Vortice.Direct3D11.InputElementDescription;
using Filter = Vortice.Direct3D11.Filter;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace AguaTanques.Rendering;

/// <summary>
/// Dibuja el prototipo con Direct3D 11 (adaptado del renderizador del proyecto del mando): sombra proyectada,
/// materiales físicos, halo de las luces y, además, piezas translucidas (agua, acrílico y haz del sensor) que se
/// dibujan al final, de atrás hacia adelante. Se crea en cualquier hilo y después se usa siempre desde uno.
/// </summary>
public sealed class RenderizadorTanque : IDisposable
{
    private const uint ShadowSize = 4096, Samples = 4;
    private const Format Hdr = Format.R16G16B16A16_Float;
    private static readonly Vector3 Key = Vector3.Normalize(new Vector3(-.50f, .95f, .85f));

    private readonly EscenaTanque _scene;
    private readonly List<IDisposable> _owned = [];
    private readonly List<IDisposable> _sized = [];
    private readonly Dictionary<Pieza, Recursos> _recursos = [];
    private int _version = -1;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VertexShader _sceneVertex, _shadowVertex, _screenVertex;
    private readonly ID3D11PixelShader _scenePixel, _bright, _blur, _finish;
    private readonly ID3D11InputLayout _layout;
    private readonly ID3D11Buffer _frame, _object, _post;
    private readonly ID3D11SamplerState _smooth, _clamp, _compare;
    private readonly ID3D11RasterizerState _solid, _biased;
    private readonly ID3D11DepthStencilState _depthOn, _depthRead, _depthOff;
    private readonly ID3D11BlendState _mezcla;
    private readonly ID3D11DepthStencilView _shadowDepth;
    private readonly ID3D11ShaderResourceView _shadowView;
    private readonly ID2D1Factory _d2d;
    private readonly IDWriteFactory _dwrite;
    private readonly ID3D11ShaderResourceView _empty;

    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _color, _haloA, _haloB, _output;
    private ID3D11Texture2D? _colorTexture, _resolvedTexture;
    private ID3D11DepthStencilView? _depth;
    private ID3D11ShaderResourceView? _resolved, _haloAView, _haloBView;

    private sealed class Recursos
    {
        public required ID3D11Buffer Vertices, Indices;
        public ID3D11ShaderResourceView? Superficie, Luz;
        public int VersionTextura = -1;
        public int VersionMalla = -1;
    }

    [StructLayout(LayoutKind.Sequential)] private struct FrameData { public Matrix4x4 View, Light; public Vector4 Eye, Key, Corte; }
    [StructLayout(LayoutKind.Sequential)] private struct ObjectData { public Matrix4x4 World; public Vector4 Albedo, Emissive, Highlight, Glass, Extra, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct PostData { public Vector4 Step, Shadow; }

    public RenderizadorTanque(EscenaTanque scene)
    {
        _scene = scene;
        const DeviceCreationFlags flags = DeviceCreationFlags.BgraSupport;
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        // Sin tarjeta gráfica compatible se usa el dibujado por procesador de Windows (WARP).
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, flags, levels, out _device!, out _context!).Failure)
            D3D11.D3D11CreateDevice(null, DriverType.Warp, flags, levels, out _device!, out _context!).CheckError();

        try
        {
            using var stream = typeof(RenderizadorTanque).Assembly.GetManifestResourceStream("Shaders.hlsl")!;
            using var reader = new StreamReader(stream);
            var source = reader.ReadToEnd();
            var sceneCode = Compile(source, "SceneVS", "vs_5_0");
            _sceneVertex = Own(_device.CreateVertexShader(sceneCode.Span));
            _shadowVertex = Own(_device.CreateVertexShader(Compile(source, "ShadowVS", "vs_5_0").Span));
            _screenVertex = Own(_device.CreateVertexShader(Compile(source, "ScreenVS", "vs_5_0").Span));
            _scenePixel = Own(_device.CreatePixelShader(Compile(source, "ScenePS", "ps_5_0").Span));
            _bright = Own(_device.CreatePixelShader(Compile(source, "BrightPS", "ps_5_0").Span));
            _blur = Own(_device.CreatePixelShader(Compile(source, "BlurPS", "ps_5_0").Span));
            _finish = Own(_device.CreatePixelShader(Compile(source, "FinishPS", "ps_5_0").Span));
            _layout = Own(_device.CreateInputLayout(
            [
                new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0)
            ], sceneCode.Span));

            _frame = ConstantBuffer<FrameData>();
            _object = ConstantBuffer<ObjectData>();
            _post = ConstantBuffer<PostData>();
            _smooth = Sampler(Filter.Anisotropic, 16, -.5f);
            _clamp = Sampler(Filter.MinMagMipLinear, 1);
            _compare = Sampler(Filter.ComparisonMinMagLinearMipPoint, 1);
            _solid = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
            {
                FrontCounterClockwise = true, MultisampleEnable = true, DepthClipEnable = true
            }));
            _biased = Own(_device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
            {
                DepthBias = 400, SlopeScaledDepthBias = 2.5f, DepthClipEnable = true
            }));
            _depthOn = Own(_device.CreateDepthStencilState(DepthStencilDescription.Default));
            _depthRead = Own(_device.CreateDepthStencilState(DepthStencilDescription.DepthRead));
            _depthOff = Own(_device.CreateDepthStencilState(DepthStencilDescription.None));
            // Alfa premultiplicado: el sombreador ya multiplica el color por la opacidad.
            _mezcla = Own(_device.CreateBlendState(new Vortice.Direct3D11.BlendDescription(Vortice.Direct3D11.Blend.One, Vortice.Direct3D11.Blend.InverseSourceAlpha)));

            var shadow = Own(_device.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, ShadowSize, ShadowSize, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource)));
            _shadowDepth = Own(_device.CreateDepthStencilView(shadow, new DepthStencilViewDescription(shadow, DepthStencilViewDimension.Texture2D, Format.D32_Float)));
            _shadowView = Own(_device.CreateShaderResourceView(shadow, new ShaderResourceViewDescription(shadow, ShaderResourceViewDimension.Texture2D, Format.R32_Float)));

            _d2d = Own(D2D1.D2D1CreateFactory<ID2D1Factory>());
            _dwrite = Own(DWrite.DWriteCreateFactory<IDWriteFactory>());
            _empty = Own(Texture(new Drawing(4, 4, _ => { })));
            PrepararPiezas();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Crea (o rehace) los búferes de las piezas cuando la escena cambia de forma.</summary>
    private void PrepararPiezas()
    {
        if (_version == _scene.VersionModelo) return;
        LiberarPiezas();
        // Las mallas se comparten entre piezas: un búfer por malla.
        var porMalla = new Dictionary<Mesh, (ID3D11Buffer, ID3D11Buffer)>();
        foreach (var pieza in _scene.Piezas)
        {
            if (!porMalla.TryGetValue(pieza.Mesh, out var buffers))
                porMalla[pieza.Mesh] = buffers = (Bufer(pieza.Mesh.Vertices, BindFlags.VertexBuffer), Bufer(pieza.Mesh.Indices, BindFlags.IndexBuffer));
            _recursos[pieza] = new Recursos { Vertices = buffers.Item1, Indices = buffers.Item2, VersionMalla = pieza.VersionMalla };
        }
        _version = _scene.VersionModelo;
    }

    /// <summary>Crea un búfer; una malla vacía (p. ej. un cable aún sin trazar) recibe un elemento de relleno, porque D3D11 no admite búferes de tamaño 0.</summary>
    private ID3D11Buffer Bufer<T>(T[] datos, BindFlags uso) where T : unmanaged =>
        _device.CreateBuffer(datos.Length > 0 ? datos : new T[1], uso);

    private void PrepararTexturas(Pieza pieza, Recursos recursos)
    {
        if (recursos.VersionTextura == pieza.VersionTextura) return;
        if (recursos.Superficie is { } s && s != _empty) s.Dispose();
        if (recursos.Luz is { } l && l != _empty && l != recursos.Superficie) l.Dispose();
        recursos.Superficie = pieza.Superficie is null ? _empty : Texture(pieza.Superficie);
        recursos.Luz = pieza.Luz is null ? _empty : ReferenceEquals(pieza.Luz, pieza.Superficie) ? recursos.Superficie : Texture(pieza.Luz);
        recursos.VersionTextura = pieza.VersionTextura;
    }

    /// <summary>Crea la superficie para la interfaz y devuelve el puntero que hay que asociar al panel.</summary>
    public nint CreateSwapChain(int width, int height)
    {
        using var dxgi = _device.QueryInterface<IDXGIDevice1>();
        dxgi.MaximumFrameLatency = 1;
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        _swapChain = factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, width), Height = (uint)Math.Max(1, height), Format = Format.B8G8R8A8_UNorm, BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Ignore
        });
        return _swapChain.NativePointer;
    }

    /// <summary>Ajusta la superficie a un tamaño en píxeles y a la escala de la pantalla.</summary>
    public void Resize(int width, int height, float scaleX, float scaleY)
    {
        if (_swapChain is null) return;
        ReleaseSized();
        _swapChain.ResizeBuffers(2, (uint)Math.Max(1, width), (uint)Math.Max(1, height), Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
        using var scaled = _swapChain.QueryInterface<IDXGISwapChain2>();
        scaled.MatrixTransform = Matrix3x2.CreateScale(1 / scaleX, 1 / scaleY);
    }

    /// <summary>Dibuja el estado actual y lo muestra (sincronizado con la pantalla: ~60 fps).</summary>
    public void Present()
    {
        if (_swapChain is null) return;
        if (_output is null)
        {
            using var buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
            CreateTargets(buffer);
        }
        Draw();
        _swapChain.Present(1, PresentFlags.None).CheckError();
    }

    /// <summary>Dibuja en memoria y devuelve los píxeles BGRA. Para pruebas y capturas.</summary>
    public byte[] Capture(int width, int height)
    {
        ReleaseSized();
        using var target = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        using var staging = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        CreateTargets(target);
        Draw();
        ReleaseSized();
        _context.CopyResource(staging, target);
        var map = _context.Map(staging, 0, MapMode.Read);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, pixels, y * width * 4, width * 4);
        _context.Unmap(staging, 0);
        return pixels;
    }

    private void CreateTargets(ID3D11Texture2D output)
    {
        var (width, height) = (output.Description.Width, output.Description.Height);
        _output = Size(_device.CreateRenderTargetView(output));
        _colorTexture = Size(_device.CreateTexture2D(new Texture2DDescription(Hdr, width, height, 1, 1, BindFlags.RenderTarget, sampleCount: Samples)));
        _color = Size(_device.CreateRenderTargetView(_colorTexture));
        var depth = Size(_device.CreateTexture2D(new Texture2DDescription(Format.D32_Float, width, height, 1, 1, BindFlags.DepthStencil, sampleCount: Samples)));
        _depth = Size(_device.CreateDepthStencilView(depth));
        (_resolvedTexture, _, _resolved) = Target(width, height);
        (_, _haloA, _haloAView) = Target(Math.Max(1, width / 4), Math.Max(1, height / 4));
        (_, _haloB, _haloBView) = Target(Math.Max(1, width / 4), Math.Max(1, height / 4));

        (ID3D11Texture2D, ID3D11RenderTargetView, ID3D11ShaderResourceView) Target(uint w, uint h)
        {
            var texture = Size(_device.CreateTexture2D(new Texture2DDescription(Hdr, w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource)));
            return (texture, Size(_device.CreateRenderTargetView(texture)), Size(_device.CreateShaderResourceView(texture)));
        }
    }

    private void Draw()
    {
        PrepararPiezas();
        var (width, height) = (_colorTexture!.Description.Width, _colorTexture.Description.Height);
        // Al acercarse, el mapa de sombras cubre solo lo que se ve: así las sombras también salen nítidas.
        const float ladoSombra = 7.5f;
        var visible = MathF.Max(_scene.Width, _scene.Height) / _scene.PixelsPerUnit;
        var lado = Math.Clamp(visible * 1.5f, .8f, ladoSombra);
        var light = Matrix4x4.CreateLookAt(Key * 8, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreateOrthographic(lado, lado, 2, 14);
        Update(_frame, new FrameData
        {
            View = _scene.ViewProjection, Light = light, Eye = new Vector4(0, 0, EscenaTanque.CameraDistance, 1), Key = new Vector4(Key, lado / ladoSombra),
            Corte = _scene.PlanoCorte
        });

        _context.ClearState();
        _context.IASetInputLayout(_layout);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ID3D11Buffer[] constants = [_frame, _object, _post];
        for (uint slot = 0; slot < 3; slot++)
        {
            _context.VSSetConstantBuffer(slot, constants[slot]);
            _context.PSSetConstantBuffer(slot, constants[slot]);
        }
        _context.PSSetSampler(0, _smooth);
        _context.PSSetSampler(1, _compare);
        _context.OMSetDepthStencilState(_depthOn);

        var visibles = _scene.Piezas.Where(p => p.Visible && p.OpacidadActual > .001f).ToList();
        var opacas = visibles.Where(p => p.OpacidadActual >= .999f && p.RadioPiso == 0).ToList();
        // Translúcidas: primero el piso y luego de la más lejana a la más cercana.
        var translucidas = visibles.Where(p => p.OpacidadActual < .999f || p.RadioPiso > 0)
            .OrderBy(p => p.RadioPiso > 0 ? 0 : 1).ThenBy(p => Vector3.Transform((p.Mesh.Low + p.Mesh.High) / 2, p.Mundo).Z).ToList();

        // 1. Profundidad vista desde la luz principal (solo proyectan sombra las piezas opacas).
        _context.ClearDepthStencilView(_shadowDepth, DepthStencilClearFlags.Depth, 1, 0);
        _context.OMSetRenderTargets((ID3D11RenderTargetView)null!, _shadowDepth);
        _context.RSSetState(_biased);
        _context.RSSetViewport(0, 0, ShadowSize, ShadowSize);
        _context.VSSetShader(_shadowVertex);
        DrawParts(opacas);

        // 2. Piezas opacas y después las translúcidas, mezcladas sin escribir profundidad.
        _context.ClearRenderTargetView(_color!, new Color4(0, 0, 0, 0));
        _context.ClearDepthStencilView(_depth!, DepthStencilClearFlags.Depth, 1, 0);
        _context.OMSetRenderTargets(_color!, _depth);
        _context.RSSetState(_solid);
        _context.RSSetViewport(0, 0, width, height);
        _context.VSSetShader(_sceneVertex);
        _context.PSSetShader(_scenePixel);
        _context.PSSetShaderResource(2, _shadowView);
        DrawParts(opacas);
        _context.OMSetBlendState(_mezcla);
        _context.OMSetDepthStencilState(_depthRead);
        DrawParts(translucidas);
        _context.OMSetBlendState(null);
        _context.ResolveSubresource(_resolvedTexture!, 0, _colorTexture, 0, Hdr);

        // 3. Halo de las luces y revelado final.
        _context.IASetInputLayout(null);
        _context.VSSetShader(_screenVertex);
        _context.OMSetDepthStencilState(_depthOff);
        _context.PSSetSampler(0, _clamp);
        var (w, h) = (Math.Max(1, width / 4), Math.Max(1, height / 4));
        var spread = Math.Clamp(_scene.PixelsPerUnit * width / _scene.Width / 4 * .022f, .4f, 1.4f); // más separación entre muestras deja rayas al acercarse
        Pass(_bright, _haloA!, _resolved!, null, w, h, new Vector4(1f / width, 1f / height, 0, 0));
        Pass(_blur, _haloB!, _haloAView!, null, w, h, new Vector4(spread / w, 0, 0, 0));
        Pass(_blur, _haloA!, _haloBView!, null, w, h, new Vector4(0, spread / h, 0, 0));
        Pass(_finish, _output!, _resolved!, _haloAView, width, height, Vector4.Zero);
    }

    private void DrawParts(List<Pieza> piezas)
    {
        var tiempo = _scene.Tiempo;
        foreach (var pieza in piezas)
        {
            var recursos = _recursos[pieza];
            if (pieza.Dinamica && recursos.VersionMalla != pieza.VersionMalla)
            {
                // Cada pieza dinámica tiene su propia malla (no se comparte), así que se pueden soltar sus búferes.
                recursos.Vertices.Dispose();
                recursos.Indices.Dispose();
                recursos.Vertices = Bufer(pieza.Mesh.Vertices, BindFlags.VertexBuffer);
                recursos.Indices = Bufer(pieza.Mesh.Indices, BindFlags.IndexBuffer);
                recursos.VersionMalla = pieza.VersionMalla;
            }
            PrepararTexturas(pieza, recursos);
            var radioPiso = pieza.RadioPiso > 0 ? new Vector3(pieza.Mundo.M11, pieza.Mundo.M12, pieza.Mundo.M13).Length() : 0;
            var cortable = pieza.Nombre is "tanque_pared" or "tanque_tapa" or "agua" or "tanque_aro_arriba" or "tanque_aro_abajo";
            Update(_object, new ObjectData
            {
                World = pieza.Mundo,
                Albedo = new Vector4(pieza.Color.Linear(), (float)Math.Clamp(.78 - pieza.Brillo * .62, .12, .9)),
                Emissive = new Vector4((pieza.Emisivo?.Linear() ?? Vector3.Zero) * 2.4f * pieza.Encendido, pieza.Luz is null ? 0 : 2.4f * pieza.Encendido),
                Highlight = new Vector4(pieza.Resalte * .62f, pieza.Superficie is null ? 0 : 1),
                Glass = Vector4.Zero,
                Extra = new Vector4(tiempo, pieza.EsAgua ? 1 : 0, Math.Clamp(pieza.OpacidadActual, 0, 1), radioPiso),
                Flags = new Vector4(cortable ? 1 : 0, 0, 0, 0)
            });
            _context.PSSetShaderResource(0, recursos.Superficie);
            _context.PSSetShaderResource(1, recursos.Luz);
            _context.IASetVertexBuffer(0, recursos.Vertices, (uint)Unsafe.SizeOf<Vertex>());
            _context.IASetIndexBuffer(recursos.Indices, Format.R32_UInt, 0);
            _context.DrawIndexed((uint)pieza.Mesh.Indices.Length, 0, 0);
        }
    }

    private void Pass(ID3D11PixelShader shader, ID3D11RenderTargetView target, ID3D11ShaderResourceView source, ID3D11ShaderResourceView? extra, uint width, uint height, Vector4 step)
    {
        // Sin la sombra falsa del mando: aquí el piso recibe la sombra de verdad.
        Update(_post, new PostData { Step = step, Shadow = new Vector4(.5f, .5f, 1e-4f, 1e-4f) });
        _context.PSUnsetShaderResource(0);
        _context.PSUnsetShaderResource(1);
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(0, 0, width, height);
        _context.PSSetShader(shader);
        _context.PSSetShaderResource(0, source);
        if (extra is not null) _context.PSSetShaderResource(1, extra);
        _context.Draw(3, 0);
    }

    private ID3D11ShaderResourceView Texture(Drawing drawing)
    {
        // Se dibuja a drawing.Escala píxeles por unidad (los PPP hacen el escalado: el texto se traza de nuevo, no se estira).
        var escala = Math.Clamp(drawing.Escala, 1, Math.Max(1, 8192 / Math.Max(drawing.Width, drawing.Height)));
        var (width, height) = ((uint)(drawing.Width * escala), (uint)(drawing.Height * escala));
        using var canvas = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, width, height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using (var surface = canvas.QueryInterface<IDXGISurface>())
        using (var target = _d2d.CreateDxgiSurfaceRenderTarget(surface, new RenderTargetProperties(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)) { DpiX = 96 * escala, DpiY = 96 * escala }))
        using (var painter = new Painter(_d2d, _dwrite, target))
        {
            target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            target.BeginDraw();
            target.Clear(new Color4(0, 0, 0, 0));
            drawing.Paint(painter);
            target.EndDraw().CheckError();
        }

        using var texture = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, width, height, 1, 0,
            BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.GenerateMips));
        _context.CopySubresourceRegion(texture, 0, 0, 0, 0, canvas, 0);
        var view = _device.CreateShaderResourceView(texture);
        _context.GenerateMips(view);
        return view;
    }

    private static ReadOnlyMemory<byte> Compile(string source, string entry, string profile) =>
        Compiler.Compile(source, entry, "Shaders.hlsl", profile, ShaderFlags.OptimizationLevel3);

    private ID3D11SamplerState Sampler(Filter filter, uint anisotropy, float sesgo = 0) => Own(_device.CreateSamplerState(new SamplerDescription(
        filter, TextureAddressMode.Clamp, sesgo, anisotropy, ComparisonFunction.LessEqual, 0, float.MaxValue)));

    private ID3D11Buffer ConstantBuffer<T>() where T : unmanaged =>
        Own(_device.CreateBuffer((uint)Unsafe.SizeOf<T>(), BindFlags.ConstantBuffer));

    private void Update<T>(ID3D11Buffer buffer, T data) where T : unmanaged => _context.UpdateSubresource(in data, buffer);

    private T Own<T>(T resource) where T : IDisposable { _owned.Add(resource); return resource; }
    private T Size<T>(T resource) where T : IDisposable { _sized.Add(resource); return resource; }

    private void ReleaseSized()
    {
        _context.ClearState();
        for (var i = _sized.Count - 1; i >= 0; i--) _sized[i].Dispose();
        _sized.Clear();
        _output = null;
        _context.Flush();
    }

    /// <summary>Suelta los búferes y texturas de las piezas (varias piezas comparten la misma malla).</summary>
    private void LiberarPiezas()
    {
        var recursos = new HashSet<IDisposable>(ReferenceEqualityComparer.Instance);
        foreach (var r in _recursos.Values)
        {
            recursos.Add(r.Vertices);
            recursos.Add(r.Indices);
            if (r.Superficie is { } s && s != _empty) recursos.Add(s);
            if (r.Luz is { } l && l != _empty) recursos.Add(l);
        }
        foreach (var r in recursos) r.Dispose();
        _recursos.Clear();
    }

    public void Dispose()
    {
        ReleaseSized();
        _swapChain?.Dispose();
        _swapChain = null;
        LiberarPiezas();
        for (var i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
        _owned.Clear();
        _context.Dispose();
        _device.Dispose();
    }
}
