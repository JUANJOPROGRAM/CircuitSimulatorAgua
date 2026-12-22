# -*- coding: utf-8 -*-
"""Genera datos/sintetico.csv: dataset SINTETICO (no son mediciones reales).

Escenario A (vivienda): tanque cilindrico, minibomba con histeresis y
abastecimiento por sectores. Ecuaciones del informe: nivel h = Hs - d,
volumen V = pi r^2 h, caudal neto Q = (Vk - Vk-1)/dt (ec. 4).
Uso: python modelo/generar_sintetico.py [--sector A|B|C] [--semillas 42]
"""
import argparse
import json
import math
from pathlib import Path

import numpy as np
import pandas as pd

RAIZ = Path(__file__).resolve().parents[1]

# ---- Parametros del tanque de referencia (escenario A) ----
RADIO_M = 0.50
H_MAX_M = 1.27          # altura util
HS_M = 1.55             # altura del sensor sobre el fondo
DELTA_H_M = 0.05        # histeresis de la bomba
CAUDAL_BOMBA_LH = 600.0
AREA_M2 = math.pi * RADIO_M ** 2
CAPACIDAD_L = AREA_M2 * H_MAX_M * 1000.0
V_MIN_L = 0.10 * CAPACIDAD_L
SIGMA_SENSOR_CM = 0.3
SEMANAS = 8
INICIO = "2026-09-07 00:00"   # lunes

# Sectores: ventanas [inicio, fin) por hora y dias de la semana (0=lunes) o "alternos"
SECTORES = {
    "A": {"ventanas": [(5, 10)], "dias": "diario"},
    "B": {"ventanas": [(14, 18)], "dias": "alternos"},   # dias pares del calendario
    "C": {"ventanas": [(20, 23)], "dias": [0, 2, 4, 6]},  # lun, mie, vie, dom
}


def perfil_horario(fin_semana):
    """Fraccion del consumo diario por hora (suma 1). Supuesto sintetico."""
    p = np.full(24, 0.004)
    p[0:5] = 0.001
    if not fin_semana:
        p[6:9] = [0.10, 0.14, 0.09]
        p[9:12] = 0.035
        p[12:14] = 0.05
        p[14:18] = 0.03
        p[18:22] = [0.08, 0.10, 0.08, 0.04]
        p[22:24] = 0.012
    else:
        p[7:10] = [0.06, 0.10, 0.10]
        p[10:12] = 0.05
        p[12:15] = [0.09, 0.09, 0.06]
        p[15:18] = 0.03
        p[18:22] = [0.08, 0.09, 0.07, 0.04]
        p[22:24] = 0.012
    return p / p.sum()


def hay_suministro(sector, dia_idx, dia_sem, hora, estiaje):
    cfg = SECTORES[sector]
    if cfg["dias"] == "alternos" and dia_idx % 2 != 0:
        return 0
    if isinstance(cfg["dias"], list) and dia_sem not in cfg["dias"]:
        return 0
    for ini, fin in cfg["ventanas"]:
        if estiaje:  # ventana reducida a la mitad (se conserva el inicio)
            fin = ini + math.ceil((fin - ini) / 2)
        if ini <= hora < fin:
            return 1
    return 0


def generar(sector="A", semilla=42):
    rng = np.random.default_rng(semilla)
    n = SEMANAS * 7 * 24
    ts = pd.date_range(INICIO, periods=n, freq="h")
    dias = SEMANAS * 7

    # Cortes de servicio: 2-4 eventos de 1-3 dias; el ultimo siempre cae en el
    # tramo final para que el conjunto de prueba contenga al menos uno.
    n_cortes = int(rng.integers(2, 5))
    tramos = np.array_split(np.arange(dias - 3), n_cortes)
    corte = np.zeros(dias, dtype=bool)
    eventos = []
    for tr in tramos:
        ini = int(rng.choice(tr[len(tr) // 4:] if len(tr) > 4 else tr))
        dur = int(rng.integers(1, 4))
        if tr is tramos[-1]:  # el ultimo corte cae en el tramo de prueba (dias 49-53)
            ini = int(rng.integers(49, 54))
        corte[ini:ini + dur] = True
        eventos.append((ini, dur))
    # Estiaje: semanas 5 y 6 (indices 4 y 5)
    estiaje_dia = np.zeros(dias, dtype=bool)
    estiaje_dia[4 * 7:6 * 7] = True

    # Demanda (L/h) con ruido multiplicativo
    demanda = np.zeros(n)
    for d in range(dias):
        fin_sem = (d % 7) >= 5
        total = max(300.0, rng.normal(550.0 if not fin_sem else 600.0, 55.0))
        base = perfil_horario(fin_sem) * total
        ruido = rng.lognormal(0.0, 0.25, 24)
        cero = (rng.random(24) < 0.06) & (np.arange(24) > 9) & (np.arange(24) < 18)
        h = base * ruido
        h[cero] = 0.0
        demanda[d * 24:(d + 1) * 24] = h

    temp = (14 + 6 * np.sin(2 * np.pi * (np.arange(n) % 24 - 9) / 24)
            + rng.normal(0, 0.8, n))  # 8-20 C aprox

    # Simulacion minuto a minuto de nivel, bomba e histeresis
    v = 0.9 * CAPACIDAD_L
    bomba_on = False
    v_prev_ref = v
    filas = []
    for i in range(n):
        d = i // 24
        hora = i % 24
        sem = (d % 7)
        abast = 0 if corte[d] else hay_suministro(sector, d, sem, hora, estiaje_dia[d])
        q_min = demanda[i] / 60.0
        consumo = 0.0
        ingreso = 0.0
        minutos_on = 0
        for _ in range(60):
            h = v / AREA_M2 / 1000.0
            if h >= H_MAX_M:
                bomba_on = False
            elif h < H_MAX_M - DELTA_H_M:
                bomba_on = True
            entra = (CAUDAL_BOMBA_LH / 60.0) if (bomba_on and abast) else 0.0
            if entra > 0:
                minutos_on += 1
            sale = min(q_min, v)  # no se consume mas de lo disponible
            v = min(CAPACIDAD_L, v + entra - sale)
            ingreso += entra
            consumo += sale
        # Medicion: distancia con ruido, nivel y volumen derivados (ecs. del informe)
        h_real = v / AREA_M2 / 1000.0
        dist_cm = (HS_M - h_real) * 100.0 + rng.normal(0, SIGMA_SENSOR_CM)
        nivel_m = max(0.0, HS_M - dist_cm / 100.0)
        vol_med = AREA_M2 * nivel_m * 1000.0
        filas.append({
            "timestamp": ts[i], "distancia": round(dist_cm, 2),
            "temperatura": round(float(temp[i]), 2), "nivel": round(nivel_m, 4),
            "volumen": round(vol_med, 2), "bomba": int(minutos_on >= 30),
            "abastecimiento": abast, "consumo": round(consumo, 3),
            "_vreal": v, "_ingreso": ingreso,
        })
    df = pd.DataFrame(filas)
    vol = df["volumen"].to_numpy()
    vprev = np.concatenate([[0.9 * CAPACIDAD_L], vol[:-1]])
    df["caudal_neto"] = np.round((vol - vprev) / 60.0, 4)  # L/min (ec. 4)
    h_pct = df["volumen"] / CAPACIDAD_L

    def alarma(r):
        if r["volumen"] < V_MIN_L:
            return "critico"
        if r["volumen"] < 0.25 * CAPACIDAD_L:
            return "bajo"
        if r["nivel"] >= H_MAX_M - 0.005:
            return "alto"
        return "normal"
    df["estado_alarma"] = df.apply(alarma, axis=1)
    cols = ["timestamp", "distancia", "temperatura", "nivel", "volumen",
            "caudal_neto", "bomba", "abastecimiento", "estado_alarma", "consumo"]
    return df[cols], eventos, estiaje_dia


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sector", default="A", choices=list(SECTORES))
    ap.add_argument("--semilla", type=int, default=42)
    a = ap.parse_args()
    df, eventos, _ = generar(a.sector, a.semilla)
    salida = RAIZ / "datos" / "sintetico.csv"
    salida.parent.mkdir(exist_ok=True)
    df.to_csv(salida, index=False)
    print(f"SINTETICO: {len(df)} filas -> {salida}")
    print(f"Capacidad {CAPACIDAD_L:.1f} L, V_min {V_MIN_L:.1f} L, sector {a.sector}")
    print("Cortes (dia_inicio, dias):", eventos)
    print(df["estado_alarma"].value_counts().to_string())
    print("Consumo diario medio (L):", round(df["consumo"].sum() / (len(df) / 24), 1))
    (RAIZ / "datos" / "sintetico_meta.json").write_text(json.dumps({
        "sintetico": True, "sector": a.sector, "semilla": a.semilla,
        "capacidad_l": round(CAPACIDAD_L, 2), "v_min_l": round(V_MIN_L, 2),
        "cortes": eventos, "sectores": {k: {"ventanas": v["ventanas"], "dias": v["dias"]}
                                       for k, v in SECTORES.items()},
    }, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
