"""``python -m proofmark <module or file.py>...``: the backend process ``proofmark run`` starts."""

import sys

from .backend import serve

if len(sys.argv) < 2:
    sys.exit("usage: proofmark run <claims> -- python -m proofmark <module or file.py>...")
serve(sys.argv[1:])
