# -*- coding: utf-8 -*-
"""Paso 2.1a: descarga y conversion del dataset publico (Mendeley Data).

Household Water consumption dataset, Nair et al., DOI 10.17632/s6tt6j22p9.2
(CC BY 4.0 segun la API publica de Mendeley). Solo se descarga el Tanque 1
(carpeta con 13 hojas de datos) y el 'Data Description.txt'.
Salida: datos/publico_horario.csv (+ datos/raw/mendeley/, ignorada por git).
"""
import json
import sys
import urllib.request
from pathlib import Path

import numpy as np
import pandas as pd

RAIZ = Path(__file__).resolve().parents[1]
RAW = RAIZ / "datos" / "raw" / "mendeley"
API = "https://data.mendeley.com/public-api/datasets/s6tt6j22p9"
CARPETA_TANQUE1 = "8e9d7180"   # prefijo de folder_id (se verifica abajo)
D_LLENO, D_VACIO = 19.0, 88.0  # cm, segun la descripcion del dataset


def _bajar(url, destino):
    req = urllib.request.Request(url, headers={"User-Agent": "cliente-python"})
    with urllib.request.urlopen(req, timeout=120) as r, open(destino, "wb") as f:
        f.write(r.read())


def descargar():
    RAW.mkdir(parents=True, exist_ok=True)
    meta = RAW / "dataset.json"
    if not meta.exists():
        _bajar(API, meta)
    d = json.loads(meta.read_text(encoding="utf-8"))
    print("Licencia declarada:", d["data_licence"]["full_name"], "-", d["data_licence"]["url"])
    archivos = d["files"]
    # Data Description (raiz): pedir listado de raiz
    raiz = json.loads(urllib.request.urlopen(urllib.request.Request(API + "/files?folder_id=root&version=2", headers={"User-Agent": "cliente-python"})).read())
    for f in raiz:
        destino = RAW / f["filename"]
        if not destino.exists():
            _bajar(f["content_details"]["download_url"], destino)
    for f in archivos:
        if not f.get("folder_id", "").startswith(CARPETA_TANQUE1):
            continue
        destino = RAW / ("tanque1_" + f["filename"])
        if not destino.exists():
            _bajar(f["content_details"]["download_url"], destino)
    return sorted([p for p in RAW.glob("tanque1_*.xlsx") if p.stem.split("_")[1].isdigit()], key=lambda p: int(p.stem.split("_")[1]))


def convertir(archivos):
    """Distancia (cm) -> % de llenado -> serie horaria con consumo derivado."""
    partes = []
    for p in archivos:
        df = pd.read_excel(p)
        df.columns = ["timestamp", "entry_id", "distancia"]
        partes.append(df)
    d = pd.concat(partes).drop_duplicates("entry_id").sort_values("timestamp")
    d["timestamp"] = pd.to_datetime(d["timestamp"])
    d = d.set_index("timestamp")
    d["distancia"] = pd.to_numeric(d["distancia"], errors="coerce")
    # Descarta lecturas fuera del rango fisico declarado (19-88 cm, con 3 cm de margen)
    d = d[(d["distancia"] >= D_LLENO - 3) & (d["distancia"] <= D_VACIO + 3)]
    d["pct"] = (100 - 100 * (d["distancia"] - D_LLENO) / (D_VACIO - D_LLENO)).clip(0, 100)
    # Mediana movil de 15 muestras (~10 min) contra el ruido de +-1 cm
    d["pct_s"] = d["pct"].rolling(15, center=True, min_periods=5).median()
    dif = d["pct_s"].diff()
    # Saltos entre archivos distantes no cuentan como llenado/consumo
    hueco = d.index.to_series().diff() > pd.Timedelta(minutes=10)
    dif[hueco] = np.nan
    d["subida"] = dif.clip(lower=0)
    d["bajada"] = (-dif).clip(lower=0)
    h = d.resample("h").agg({"pct_s": "mean", "distancia": "mean", "subida": "sum",
                            "bajada": "sum", "entry_id": "count"})
    h = h.rename(columns={"entry_id": "n_muestras", "pct_s": "pct_llenado"})
    h["pct_llenado"] = h["pct_llenado"].where(h["n_muestras"] >= 30)
    h["bomba"] = (h["subida"] > 2.0).astype(int)   # llenado detectado (>2 % de subida acumulada)
    # Consumo (en % del tanque por hora) solo en horas sin llenado y con datos completos
    valido = (h["n_muestras"] >= 30) & (h["bomba"] == 0)
    h["consumo_pct"] = h["bajada"].where(valido)
    h["abastecimiento"] = h["bomba"]  # el dataset no trae horario de red: se usa el llenado detectado
    h.insert(0, "timestamp", h.index)
    return h.reset_index(drop=True)


if __name__ == "__main__":
    fs = descargar()
    h = convertir(fs)
    salida = RAIZ / "datos" / "publico_horario.csv"
    h.round(4).to_csv(salida, index=False)
    ok = h["consumo_pct"].notna()
    print(f"{len(fs)} archivos -> {len(h)} horas ({h['n_muestras'].gt(0).sum()} con datos, "
          f"{int(h['bomba'].sum())} con llenado, {int(ok.sum())} con consumo derivado)")
    print("Rango:", h["timestamp"].min(), "->", h["timestamp"].max())
    print("Consumo medio (% tanque/h) en horas validas:", round(h["consumo_pct"].mean(), 3))
    print("Guardado:", salida)
