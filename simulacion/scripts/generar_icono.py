"""Genera el icono de la app (Assets/AppIcon.ico) y el logo (Assets/Logo.png) dibujándolos en código.

Diseño: cuadrado redondeado con degradado de agua (cian -> azul -> violeta), una gota blanca y, dentro,
el nivel de agua con una ola (el "tanque" que se mide). Se dibuja a 1024 px y se reduce para que quede nítido.
Uso:  venv\\Scripts\\python.exe simulacion\\scripts\\generar_icono.py
"""
import math
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter

S = 1024
SALIDA = Path(__file__).resolve().parents[1] / "src" / "AguaTanques.Desktop" / "Assets"


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def degradado(tam, colores):
    """Degradado diagonal con varias paradas [(t, rgb)]."""
    img = Image.new("RGB", (tam, tam))
    px = img.load()
    for y in range(tam):
        for x in range(tam):
            t = (x + y) / (2 * (tam - 1))
            for (t0, c0), (t1, c1) in zip(colores, colores[1:]):
                if t0 <= t <= t1:
                    px[x, y] = lerp(c0, c1, (t - t0) / (t1 - t0))
                    break
    return img


def gota(tam, escala=1.0, cx=512, cy=600, r=230, apex=200):
    """Máscara de una gota: círculo + triángulo tangente hasta el vértice."""
    m = Image.new("L", (tam, tam), 0)
    d = ImageDraw.Draw(m)
    r *= escala
    apex = cy - (cy - apex) * escala
    dist = cy - apex
    th = math.acos(r / dist)
    t1 = (cx - r * math.sin(th), cy - r * math.cos(th))
    t2 = (cx + r * math.sin(th), cy - r * math.cos(th))
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=255)
    d.polygon([(cx, apex), t1, t2], fill=255)
    return m


def main():
    SALIDA.mkdir(parents=True, exist_ok=True)

    # Fondo: cuadrado redondeado con degradado.
    fondo = degradado(S, [(0, (54, 209, 220)), (0.55, (59, 130, 246)), (1, (109, 93, 246))]).convert("RGBA")
    forma = Image.new("L", (S, S), 0)
    ImageDraw.Draw(forma).rounded_rectangle([40, 40, S - 40, S - 40], radius=230, fill=255)
    lienzo = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    lienzo.paste(fondo, (0, 0), forma)

    # Sombra suave de la gota.
    sombra = gota(S).filter(ImageFilter.GaussianBlur(28))
    capa = Image.new("RGBA", (S, S), (10, 30, 80, 0))
    capa.putalpha(sombra.point(lambda v: int(v * 0.35)))
    lienzo.alpha_composite(capa, (0, 24))

    # Gota blanca.
    blanco = Image.new("RGBA", (S, S), (255, 255, 255, 255))
    lienzo.paste(blanco, (0, 0), gota(S))

    # Agua dentro de la gota: por debajo de una ola.
    ola = Image.new("L", (S, S), 0)
    puntos = [(x, 610 + 28 * math.sin((x - 280) / 470 * 2 * math.pi)) for x in range(0, S + 1, 8)]
    ImageDraw.Draw(ola).polygon(puntos + [(S, S), (0, S)], fill=255)
    interior = gota(S, escala=0.80, cy=612)
    agua_mascara = ImageChops.multiply(ola, interior)
    agua = degradado(S, [(0, (80, 200, 255)), (1, (40, 100, 235))]).convert("RGBA")
    lienzo.paste(agua, (0, 0), agua_mascara)

    # Brillo en la gota.
    brillo = Image.new("L", (S, S), 0)
    ImageDraw.Draw(brillo).ellipse([395, 470, 450, 560], fill=200)
    lienzo.paste(Image.new("RGBA", (S, S), (190, 225, 255, 255)), (0, 0), ImageChops.multiply(brillo, ImageChops.invert(agua_mascara)))

    logo = lienzo.resize((256, 256), Image.LANCZOS)
    logo.save(SALIDA / "Logo.png")
    tamanos = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    lienzo.resize((256, 256), Image.LANCZOS).save(SALIDA / "AppIcon.ico", sizes=[(t, t) for t in tamanos])
    print("Icono generado en", SALIDA)


if __name__ == "__main__":
    main()
