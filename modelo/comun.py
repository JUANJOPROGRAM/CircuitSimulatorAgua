# -*- coding: utf-8 -*-
"""Funciones comunes: variables del modelo, evaluador sin sklearn, baseline (ec. 5)
y estimacion ML del tiempo al vaciado (ec. 6).

El evaluador de arboles replica lo que hara la app en C#: se compara el valor
como float32 contra el umbral (asi lo hace scikit-learn) y se va a la izquierda
si x[feature] <= umbral.
"""
import math

import numpy as np

FEATURES = ["hora_sin", "hora_cos", "dia_semana", "fin_semana",
            "lag1", "lag2", "lag3", "lag24", "volumen", "abastecimiento"]

# Parametros del tanque de referencia (los mismos de generar_sintetico.py)
CAPACIDAD_L = math.pi * 0.5 ** 2 * 1.27 * 1000.0
V_MIN_L = 0.10 * CAPACIDAD_L
CAUDAL_LLENADO_LH = 600.0
HORIZONTE_H = 168


def vector_x(hora, dia_semana, hist, volumen, abast):
    """Vector de variables para la hora que empieza; hist[-1] = ultima hora completa."""
    return [math.sin(2 * math.pi * hora / 24), math.cos(2 * math.pi * hora / 24),
            float(dia_semana), 1.0 if dia_semana >= 5 else 0.0,
            hist[-1], hist[-2], hist[-3], hist[-24], float(volumen), float(abast)]


def predecir(m, x):
    """Prediccion de consumo (L) sin sklearn. m = dict con 'lineal' y opcional 'arboles'."""
    a = m.get("arboles")
    if a is None:
        lin = m["lineal"]
        return lin["intercepto"] + sum(c * v for c, v in zip(lin["coeficientes"], x))
    x32 = [float(np.float32(v)) for v in x]
    total = 0.0
    for t in a["arboles"]:
        f, u, iz, de, va = t["feature"], t["umbral"], t["izq"], t["der"], t["valor"]
        n = 0
        while f[n] >= 0:
            n = iz[n] if x32[f[n]] <= u[n] else de[n]
        total += va[n]
    return a["base"] + a["escala"] * total


def t_baseline(v_actual, hist, v_min=V_MIN_L):
    """Ec. (5): t_ref = (V_actual - V_min) / q_media, q_media = consumo horario medio 24 h."""
    q = float(np.mean(hist[-24:]))
    if v_actual <= v_min:
        return 0.0
    if q <= 1e-9:
        return math.inf
    return (v_actual - v_min) / q


def t_ml(m, v_actual, hist, t0_hora, t0_dia, abast_fn, capacidad=CAPACIDAD_L,
         v_min=V_MIN_L, caudal_llenado=CAUDAL_LLENADO_LH, horizonte=HORIZONTE_H):
    """Ec. (6) como simulacion horaria con tope de capacidad.

    t0_hora/t0_dia: hora y dia de la semana de la primera hora a predecir.
    abast_fn(k) -> 0/1 de la hora k-esima (k = 0 es la primera hora a predecir).
    Devuelve horas (entero) o None si no se vacia dentro del horizonte.
    """
    v = float(v_actual)
    hist = list(hist)
    for k in range(1, horizonte + 1):
        j = k - 1
        hora = (t0_hora + j) % 24
        dia = (t0_dia + (t0_hora + j) // 24) % 7
        ab = abast_fn(j)
        x = vector_x(hora, dia, hist, v, ab)
        q = max(0.0, predecir(m, x))
        e = caudal_llenado * ab
        v = min(capacidad, v - q + e)
        hist.append(q)
        if v <= v_min:
            return k
    return None
