# -*- coding: utf-8 -*-
"""Ejecuta todo en orden: sintetico -> dataset publico -> entrenar -> exportar."""
import subprocess
import sys
from pathlib import Path

d = Path(__file__).parent
for s in ["generar_sintetico.py", "dataset_publico.py", "entrenar.py", "exportar.py"]:
    print(f"\n=== {s} ===", flush=True)
    r = subprocess.run([sys.executable, str(d / s)], cwd=d)
    if r.returncode:
        sys.exit(r.returncode)
