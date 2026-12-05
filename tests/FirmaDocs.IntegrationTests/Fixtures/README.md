# PDFs de prueba

Los genera `make_fixtures.py` con [pikepdf](https://pikepdf.readthedocs.io/) (10.x), una sola vez, y quedan en el repositorio para que las pruebas no dependan de Python:

```sh
python3 -m venv .venv && .venv/bin/pip install pikepdf
.venv/bin/python make_fixtures.py .
```

| Archivo | Contenido |
|---|---|
| `valid.pdf` | Dos páginas con texto. |
| `encrypted-with-password.pdf` | `valid.pdf` cifrado con contraseña de usuario. |
| `encrypted-without-password.pdf` | `valid.pdf` cifrado sin contraseña de usuario: se abre, pero restringe los cambios. |

Los PDFs truncados, con contenido basura o sin páginas se arman en las pruebas a partir de `valid.pdf` o a mano.
