"""Cliente mínimo da Web API do IAS-PESSOAS-DEV (somente este host). A credencial é injetada
pelo proxy da sessão; nenhum token passa por este código."""
import json, os, ssl, sys, time, urllib.parse, urllib.request, urllib.error

HOST = os.environ.get("DV_HOST", "").rstrip("/")
if not HOST.startswith("https://") or not HOST.endswith(".dynamics.com"):
    sys.exit("Defina DV_HOST com o endereço do ambiente DEV, por exemplo https://orgxxxx.crm2.dynamics.com")
SOLUCAO = "IASPessoasOrcamento"
LOG = os.environ.get("DV_LOG", "instalacao.log")
_ctx = ssl.create_default_context(cafile=os.environ.get("SSL_CERT_FILE") or "/root/.ccr/ca-bundle.crt")


class Erro(Exception):
    def __init__(self, status, corpo):
        super().__init__(f"HTTP {status}: {corpo[:1500]}")
        self.status, self.corpo = status, corpo


def chamar(metodo, caminho, corpo=None, cabecalhos=None, solucao=True, bruto=False):
    url = caminho if caminho.startswith("http") else HOST + "/api/data/v9.2/" + caminho
    url = urllib.parse.quote(url, safe=":/?&=$(),'@%+*!;")
    h = {"Accept": "application/json", "OData-Version": "4.0", "OData-MaxVersion": "4.0"}
    dados = None
    if corpo is not None:
        if isinstance(corpo, (bytes, str)) and bruto:
            dados = corpo.encode() if isinstance(corpo, str) else corpo
        else:
            dados = json.dumps(corpo, ensure_ascii=False).encode()
            h["Content-Type"] = "application/json; charset=utf-8"
    if metodo != "GET" and solucao:
        h["MSCRM.SolutionUniqueName"] = SOLUCAO
    h.update(cabecalhos or {})
    req = urllib.request.Request(url, data=dados, method=metodo, headers=h)
    if metodo != "GET":
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(f"{time.strftime('%Y-%m-%dT%H:%M:%S')} {metodo} {url.split('?')[0]}\n")
    try:
        with urllib.request.urlopen(req, context=_ctx, timeout=300) as r:
            texto = r.read().decode("utf-8")
            if bruto:
                return r.status, dict(r.headers), texto
            id_ = r.headers.get("OData-EntityId")
            if texto:
                return json.loads(texto)
            return {"_id": id_[id_.rfind("(") + 1:-1] if id_ else None}
    except urllib.error.HTTPError as e:
        raise Erro(e.code, e.read().decode("utf-8", "replace"))


def get(caminho):
    return chamar("GET", caminho)


def lista(caminho):
    return get(caminho).get("value", [])
