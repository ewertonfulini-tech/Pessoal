#!/usr/bin/env python3
"""Instala as cartas de mérito e promoção no IAS-PESSOAS-DEV, por etapas.

Uso: DV_HOST=https://<org-do-dev>.crm2.dynamics.com python3 instalar_dev.py <etapa>
Etapas: variavel | tabelas | chaves | permissoes | plugins | apis | web | resumo | restaurar_resumo

A etapa plugins usa o assembly net462 assinado (compilado com -p:SignAssembly=true e a chave
IasPessoas.Cartas.snk, que fica fora do repositório). A etapa resumo só substitui a página se o
DEV ainda tiver o original; restaurar_resumo desfaria também alterações feitas depois na página.

Cada etapa confere o que já existe e só cria o que falta (pode ser repetida). Toda gravação
vai para a solução IASPessoasOrcamento e fica registrada em instalacao.log. Só o host do DEV
é aceito por dv.py; nada aqui toca o PROD.
"""
import base64, hashlib, json, os, sys
import dv

AQUI = os.path.dirname(os.path.abspath(__file__))
RAIZ = os.path.dirname(AQUI)
LINGUA = 1046


def rotulo(texto):
    return {"@odata.type": "Microsoft.Dynamics.CRM.Label",
            "LocalizedLabels": [{"@odata.type": "Microsoft.Dynamics.CRM.LocalizedLabel", "Label": texto, "LanguageCode": LINGUA}]}


NIVEL = {"Value": "None", "CanBeChanged": True, "ManagedPropertyLogicalName": "canmodifyrequirementlevelsettings"}


def texto(nome, exibicao, tamanho):
    return {"@odata.type": "Microsoft.Dynamics.CRM.StringAttributeMetadata", "SchemaName": nome, "DisplayName": rotulo(exibicao),
            "RequiredLevel": NIVEL, "MaxLength": tamanho, "FormatName": {"Value": "Text"}}


def memo(nome, exibicao, tamanho):
    return {"@odata.type": "Microsoft.Dynamics.CRM.MemoAttributeMetadata", "SchemaName": nome, "DisplayName": rotulo(exibicao),
            "RequiredLevel": NIVEL, "MaxLength": tamanho, "Format": "TextArea"}


def decimal(nome, exibicao, casas):
    return {"@odata.type": "Microsoft.Dynamics.CRM.DecimalAttributeMetadata", "SchemaName": nome, "DisplayName": rotulo(exibicao),
            "RequiredLevel": NIVEL, "Precision": casas, "MinValue": 0, "MaxValue": 100000000000}


def data(nome, exibicao, somente_data):
    return {"@odata.type": "Microsoft.Dynamics.CRM.DateTimeAttributeMetadata", "SchemaName": nome, "DisplayName": rotulo(exibicao),
            "RequiredLevel": NIVEL, "Format": "DateOnly" if somente_data else "DateAndTime",
            "DateTimeBehavior": {"Value": "DateOnly" if somente_data else "TimeZoneIndependent"}}


TABELAS = {
    "iasp_cartainstantaneo": {
        "exibicao": ("Instantâneo da carta", "Instantâneos das cartas"),
        "descricao": "Dados imutáveis da aprovação usados nas cartas de mérito e promoção.",
        "colunas": [
            texto("iasp_tipo", "Tipo", 20),
            texto("iasp_cenarioref", "Cenário (identificação)", 36), texto("iasp_cenarionome", "Cenário", 200),
            texto("iasp_colaboradorref", "Colaborador (identificação)", 36), texto("iasp_colaboradornome", "Colaborador", 200),
            data("iasp_vigencia", "Vigência", True),
            decimal("iasp_salarioanterior", "Salário anterior", 2), decimal("iasp_salarionovo", "Novo salário", 2),
            decimal("iasp_percentual", "Percentual", 4),
            texto("iasp_cargoanteriorref", "Cargo anterior (identificação)", 36), texto("iasp_cargoanteriornome", "Cargo anterior", 200),
            texto("iasp_cargonovoref", "Novo cargo (identificação)", 36), texto("iasp_cargonovonome", "Novo cargo", 200),
            data("iasp_aprovadoem", "Aprovado em (UTC)", False),
            texto("iasp_aprovadorref", "Aprovador (identificação)", 36), texto("iasp_aprovadornome", "Aprovador", 200),
            texto("iasp_solicitacao", "Solicitação", 100), texto("iasp_modeloversao", "Versão do modelo", 50),
            texto("iasp_origem", "Origem", 30), texto("iasp_situacao", "Situação", 20),
            memo("iasp_lacunas", "Lacunas", 4000), memo("iasp_conteudo", "Conteúdo canônico", 10000),
            texto("iasp_hash", "Hash SHA-256", 64),
        ],
        "vinculo": ("iasp_movimentosalarial", "iasp_movimentosalarial_iasp_cartainstantaneo", "iasp_movimentacaoid", "Movimentação"),
        "chave": ("iasp_chave_movimentacao", "Chave da movimentação", ["iasp_movimentacaoid"]),
    },
    "iasp_cartaemissao": {
        "exibicao": ("Emissão da carta", "Emissões das cartas"),
        "descricao": "Registro de cada emissão de carta de mérito ou promoção.",
        "colunas": [
            texto("iasp_chaveidempotencia", "Chave de emissão", 36),
            texto("iasp_liderancanome", "Liderança", 200), texto("iasp_liderancacargo", "Cargo da liderança", 200),
            texto("iasp_gentecultura", "Gente e Cultura", 200),
            data("iasp_dataemissao", "Data de emissão", True),
            texto("iasp_modeloversao", "Versão do modelo", 50), texto("iasp_hashinstantaneo", "Hash do instantâneo", 64),
            texto("iasp_situacao", "Situação", 40),
            texto("iasp_emissorref", "Emissor (identificação)", 36), texto("iasp_emissornome", "Emitida por", 200),
        ],
        "vinculo": ("iasp_cartainstantaneo", "iasp_cartainstantaneo_iasp_cartaemissao", "iasp_instantaneoid", "Instantâneo da carta"),
        "chave": ("iasp_chave_idempotencia", "Chave de emissão", ["iasp_chaveidempotencia"]),
    },
}


def existe_tabela(nome):
    return bool(dv.lista(f"EntityDefinitions?$select=LogicalName&$filter=LogicalName eq '{nome}'"))


def atributos(nome):
    return {a["LogicalName"] for a in dv.lista(f"EntityDefinitions(LogicalName='{nome}')/Attributes?$select=LogicalName")}


def etapa_variavel():
    cfg = open(os.path.join(RAIZ, "docs", "configuracao-exemplo.json"), encoding="utf-8").read()
    json.loads(cfg)
    if dv.lista("environmentvariabledefinitions?$select=schemaname&$filter=schemaname eq 'iasp_CartasConfiguracao'"):
        print("variável já existe"); return
    dv.chamar("POST", "environmentvariabledefinitions", {
        "schemaname": "iasp_CartasConfiguracao", "displayname": "Cartas — configuração",
        "description": "Nomes lógicos usados pelas cartas de mérito e promoção (JSON).",
        "type": 100000003, "defaultvalue": cfg})
    print("variável criada")


def etapa_tabelas():
    for nome, t in TABELAS.items():
        if not existe_tabela(nome):
            dv.chamar("POST", "EntityDefinitions", {
                "@odata.type": "Microsoft.Dynamics.CRM.EntityMetadata", "SchemaName": nome,
                "DisplayName": rotulo(t["exibicao"][0]), "DisplayCollectionName": rotulo(t["exibicao"][1]),
                "Description": rotulo(t["descricao"]), "OwnershipType": "OrganizationOwned",
                "IsActivity": False, "HasNotes": False, "HasActivities": False,
                "IsAuditEnabled": {"Value": True, "CanBeChanged": True, "ManagedPropertyLogicalName": "canmodifyauditsettings"},
                "Attributes": [dict(texto("iasp_name", "Nome", 100), IsPrimaryName=True)]})
            print("tabela criada:", nome)
        ja = atributos(nome)
        for c in t["colunas"]:
            if c["SchemaName"] in ja:
                continue
            dv.chamar("POST", f"EntityDefinitions(LogicalName='{nome}')/Attributes", c)
            print("  coluna:", c["SchemaName"])
        alvo, relacao, coluna, exibicao = t["vinculo"]
        if coluna not in atributos(nome):
            dv.chamar("POST", "RelationshipDefinitions", {
                "@odata.type": "Microsoft.Dynamics.CRM.OneToManyRelationshipMetadata", "SchemaName": relacao,
                "ReferencedEntity": alvo, "ReferencingEntity": nome,
                "CascadeConfiguration": {"Assign": "NoCascade", "Delete": "Restrict", "Merge": "NoCascade", "Reparent": "NoCascade",
                                         "Share": "NoCascade", "Unshare": "NoCascade", "RollupView": "NoCascade"},
                "AssociatedMenuConfiguration": {"Behavior": "DoNotDisplay", "Group": "Details", "Order": 10000},
                "Lookup": {"@odata.type": "Microsoft.Dynamics.CRM.LookupAttributeMetadata", "SchemaName": coluna,
                           "DisplayName": rotulo(exibicao), "RequiredLevel": NIVEL}})
            print("  vínculo:", coluna)


def etapa_chaves():
    for nome, t in TABELAS.items():
        chave, exibicao, colunas = t["chave"]
        atuais = dv.lista(f"EntityDefinitions(LogicalName='{nome}')/Keys?$select=LogicalName,EntityKeyIndexStatus")
        if not any(k["LogicalName"] == chave for k in atuais):
            dv.chamar("POST", f"EntityDefinitions(LogicalName='{nome}')/Keys",
                      {"SchemaName": chave, "DisplayName": rotulo(exibicao), "KeyAttributes": colunas})
            atuais = dv.lista(f"EntityDefinitions(LogicalName='{nome}')/Keys?$select=LogicalName,EntityKeyIndexStatus")
        print(nome, [(k["LogicalName"], k["EntityKeyIndexStatus"]) for k in atuais])


PAPEIS = ["IAS Pessoas - Gestão Completa", "IAS Pessoas - Aprovação de Mérito e Promoção", "IAS Pessoas - Gestão Ariana"]
# Somente leitura. As gravações são feitas pelo sistema dentro dos plug-ins, depois das
# verificações de acesso no contexto do usuário; ninguém cria, altera ou exclui diretamente.
PRIVILEGIOS = ["prvReadiasp_cartainstantaneo", "prvReadiasp_cartaemissao"]
RETIRAR = ["prvAppendToiasp_cartainstantaneo", "prvCreateiasp_cartaemissao", "prvAppendiasp_cartaemissao"]


def etapa_permissoes():
    bu = dv.get("WhoAmI")["BusinessUnitId"]
    ids = {p["name"]: p["privilegeid"] for p in dv.lista("privileges?$select=name,privilegeid&$filter=contains(name,'iasp_carta')")}
    for nome in PAPEIS:
        r = dv.lista(f"roles?$select=roleid&$filter=name eq '{nome}' and _businessunitid_value eq {bu}")
        if len(r) != 1:
            raise SystemExit("papel não encontrado de forma única: " + nome)
        dv.chamar("POST", f"roles({r[0]['roleid']})/Microsoft.Dynamics.CRM.AddPrivilegesRole", {"Privileges": [
            {"Depth": "Global", "PrivilegeId": ids[p], "BusinessUnitId": bu} for p in PRIVILEGIOS]})
        atuais = {x["privilegeid"] for x in dv.lista(f"roles({r[0]['roleid']})/roleprivileges_association?$select=privilegeid")}
        for p in RETIRAR:
            if ids[p] in atuais:
                dv.chamar("DELETE", f"roles({r[0]['roleid']})/roleprivileges_association({ids[p]})/$ref")
        print("permissões (somente leitura):", nome)


DLL = os.path.join(RAIZ, "servidor", "src", "IasPessoas.Cartas", "bin", "Release", "net462", "IasPessoas.Cartas.dll")
TIPOS = ["PluginMovimentacao", "PluginProtecao", "PluginRegistrarDadosCarta", "PluginObterDadosCarta", "PluginEmitirCarta"]


def _assembly():
    a = dv.lista("pluginassemblies?$select=pluginassemblyid,version,publickeytoken&$filter=name eq 'IasPessoas.Cartas'")
    return a[0] if a else None


def _tipo(nome):
    return dv.lista(f"plugintypes?$select=plugintypeid&$filter=typename eq 'IasPessoas.Cartas.{nome}'")[0]["plugintypeid"]


def _filtro(mensagem, tabela):
    m = dv.lista(f"sdkmessages?$select=sdkmessageid&$filter=name eq '{mensagem}'")[0]["sdkmessageid"]
    f = dv.lista(f"sdkmessagefilters?$select=sdkmessagefilterid&$filter=_sdkmessageid_value eq {m} and primaryobjecttypecode eq '{tabela}'")
    return m, f[0]["sdkmessagefilterid"]


def etapa_plugins():
    conteudo = base64.b64encode(open(DLL, "rb").read()).decode()
    print("dll sha256", hashlib.sha256(open(DLL, "rb").read()).hexdigest())
    a = _assembly()
    if a is None:
        r = dv.chamar("POST", "pluginassemblies", {"name": "IasPessoas.Cartas", "content": conteudo, "isolationmode": 2,
                                                    "sourcetype": 0, "description": "Cartas de mérito e promoção"})
        a = _assembly()
        print("assembly criado", a)
    else:
        dv.chamar("PATCH", f"pluginassemblies({a['pluginassemblyid']})", {"content": conteudo})
        print("assembly atualizado", a)
    aid = a["pluginassemblyid"]
    existentes = {t["typename"] for t in dv.lista(f"plugintypes?$select=typename&$filter=_pluginassemblyid_value eq {aid}")}
    for t in TIPOS:
        nome = "IasPessoas.Cartas." + t
        if nome not in existentes:
            dv.chamar("POST", "plugintypes", {"typename": nome, "name": nome, "friendlyname": t,
                                              "pluginassemblyid@odata.bind": f"/pluginassemblies({aid})"})
            print("tipo:", nome)

    etapas = [("PluginMovimentacao", "Update", "iasp_movimentosalarial", 40, "iasp_situacaodomovimento,statecode", True)]
    for tabela in ("iasp_cartainstantaneo", "iasp_cartaemissao"):
        for msg in ("Create", "Update", "Delete"):
            # Create/Update em pré-operação (20): dentro da transação, recebe o marcador da
            # operação pai. Na pré-validação (10) o marcador não chega (confirmado no DEV).
            etapas.append(("PluginProtecao", msg, tabela, 10 if msg == "Delete" else 20, None, False))
    for classe, msg, tabela, estagio, filtro_col, imagens in etapas:
        nome = f"IasPessoas.Cartas.{classe}: {msg} de {tabela}"
        atual = dv.lista(f"sdkmessageprocessingsteps?$select=sdkmessageprocessingstepid,stage&$filter=name eq '{nome}'")
        if atual:
            if atual[0]["stage"] != estagio:
                dv.chamar("PATCH", f"sdkmessageprocessingsteps({atual[0]['sdkmessageprocessingstepid']})", {"stage": estagio})
                print("estágio ajustado:", nome, estagio)
            continue
        m, f = _filtro(msg, tabela)
        corpo = {"name": nome, "stage": estagio, "mode": 0, "rank": 1, "supporteddeployment": 0,
                 "invocationsource": 0, "asyncautodelete": False,
                 "sdkmessageid@odata.bind": f"/sdkmessages({m})",
                 "sdkmessagefilterid@odata.bind": f"/sdkmessagefilters({f})",
                 "plugintypeid@odata.bind": f"/plugintypes({_tipo(classe)})"}
        if filtro_col:
            corpo["filteringattributes"] = filtro_col
        r = dv.chamar("POST", "sdkmessageprocessingsteps", corpo)
        sid = dv.lista(f"sdkmessageprocessingsteps?$select=sdkmessageprocessingstepid&$filter=name eq '{nome}'")[0]["sdkmessageprocessingstepid"]
        print("etapa:", nome)
        if imagens:
            for alias, tipo in (("pre", 0), ("post", 1)):
                dv.chamar("POST", "sdkmessageprocessingstepimages", {
                    "name": alias, "entityalias": alias, "imagetype": tipo, "messagepropertyname": "Target",
                    "attributes": filtro_col, "sdkmessageprocessingstepid@odata.bind": f"/sdkmessageprocessingsteps({sid})"})
                print("  imagem:", alias)


# Tipos de parâmetro: 2 Decimal, 10 String, 12 Guid.
APIS = [
    ("iasp_RegistrarDadosCarta", "Registrar dados da carta", "PluginRegistrarDadosCarta",
     [("PoliticaId", 12, False), ("MovimentacaoId", 12, False), ("SolicitacaoId", 12, False),
      ("SalarioAnterior", 2, False), ("SalarioNovo", 2, False), ("CargoAnterior", 10, True)]),
    ("iasp_ObterDadosCarta", "Obter dados da carta", "PluginObterDadosCarta", [("MovimentacaoId", 12, False)]),
    ("iasp_EmitirCarta", "Emitir carta", "PluginEmitirCarta",
     [("MovimentacaoId", 12, False), ("ChaveIdempotencia", 10, False), ("LiderancaNome", 10, False),
      ("LiderancaCargo", 10, False), ("GenteCulturaNome", 10, False), ("DataEmissao", 10, False)]),
]


def etapa_apis():
    for unico, exibicao, classe, parametros in APIS:
        if dv.lista(f"customapis?$select=customapiid&$filter=uniquename eq '{unico}'"):
            print("já existe:", unico); continue
        dv.chamar("POST", "customapis", {
            "uniquename": unico, "name": unico, "displayname": exibicao, "description": exibicao,
            "bindingtype": 0, "isfunction": False, "isprivate": False, "allowedcustomprocessingsteptype": 0,
            "PluginTypeId@odata.bind": f"/plugintypes({_tipo(classe)})",
            "CustomAPIRequestParameters": [{"uniquename": n, "name": f"{unico}.{n}", "displayname": n, "description": n,
                                            "type": t, "isoptional": o} for n, t, o in parametros],
            "CustomAPIResponseProperties": [{"uniquename": "Resultado", "name": f"{unico}.Resultado", "displayname": "Resultado",
                                             "description": "Resultado em JSON", "type": 10}]})
        print("Custom API:", unico)


WEB = [("iasp_cartamovimento.html", 1), ("iasp_cartamovimento.js", 3), ("iasp_cartas.js", 3), ("iasp_cartas_modelos.js", 3),
       ("iasp_cartamovimento.css", 2), ("iasp_cartas_fontes.css", 2), ("iasp_cartas_logo_ias.png", 5)]
RESUMO = "iasp_resumoorcamentario.html"
SHA_RESUMO_ORIGINAL = "cf491a0ee9f122f72ed0c59aac16a86882ead13eb8d3f21cb105ff2e3e6fd025"


def _publicar(nomes):
    ids = [dv.lista(f"webresourceset?$select=webresourceid&$filter=name eq '{n}'")[0]["webresourceid"] for n in nomes]
    xml = "<importexportxml><webresources>" + "".join(f"<webresource>{{{i}}}</webresource>" for i in ids) + "</webresources></importexportxml>"
    dv.chamar("POST", "PublishXml", {"ParameterXml": xml}, solucao=False)
    print("publicado:", ", ".join(nomes))


def etapa_web():
    for nome, tipo in WEB:
        conteudo = base64.b64encode(open(os.path.join(RAIZ, "web", nome), "rb").read()).decode()
        atual = dv.lista(f"webresourceset?$select=webresourceid&$filter=name eq '{nome}'")
        if atual:
            dv.chamar("PATCH", f"webresourceset({atual[0]['webresourceid']})", {"content": conteudo})
            print("atualizado:", nome)
        else:
            dv.chamar("POST", "webresourceset", {"name": nome, "displayname": nome, "webresourcetype": tipo, "content": conteudo})
            print("criado:", nome)
    _publicar([n for n, _ in WEB])


def etapa_resumo():
    """Substitui o resumo pela versão gerada por web/integracao-resumo/aplicar.py, só se o DEV ainda tem o original."""
    novo = os.environ["RESUMO_NOVO"]
    w = dv.lista(f"webresourceset?$select=webresourceid,content&$filter=name eq '{RESUMO}'")[0]
    if hashlib.sha256(base64.b64decode(w["content"])).hexdigest() != SHA_RESUMO_ORIGINAL:
        raise SystemExit("O resumo no DEV mudou desde a cópia de segurança. Nada foi alterado.")
    dv.chamar("PATCH", f"webresourceset({w['webresourceid']})", {"content": base64.b64encode(open(novo, "rb").read()).decode()})
    print("resumo atualizado; sha256 novo", hashlib.sha256(open(novo, "rb").read()).hexdigest())
    _publicar([RESUMO])


def etapa_restaurar_resumo():
    """Volta o resumo para a cópia de segurança (arquivo em RESUMO_BACKUP, conferido pelo SHA-256)."""
    original = open(os.environ["RESUMO_BACKUP"], "rb").read()
    if hashlib.sha256(original).hexdigest() != SHA_RESUMO_ORIGINAL:
        raise SystemExit("Cópia de segurança não confere.")
    w = dv.lista(f"webresourceset?$select=webresourceid&$filter=name eq '{RESUMO}'")[0]
    dv.chamar("PATCH", f"webresourceset({w['webresourceid']})", {"content": base64.b64encode(original).decode()})
    _publicar([RESUMO])


if __name__ == "__main__":
    etapas = {k[6:]: v for k, v in globals().items() if k.startswith("etapa_")}
    if len(sys.argv) != 2 or sys.argv[1] not in etapas:
        sys.exit(__doc__)
    etapas[sys.argv[1]]()
