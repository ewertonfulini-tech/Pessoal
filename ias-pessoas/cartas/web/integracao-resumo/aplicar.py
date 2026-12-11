#!/usr/bin/env python3
"""Aplica a integração das cartas em iasp_resumoorcamentario.html (cópia do DEV).

Uso: python3 aplicar.py <original.html> <saida.html>

Confere o SHA-256 do original (versão lida no DEV em 11/12/2026) e cada trecho substituído
(precisa ocorrer exatamente uma vez). Qualquer divergência interrompe sem gerar saída.
Mudanças:
  1. MeritCommandService: com `companion`, a aprovação (iasp_AprovarMovimentoMerito) e o
     registro dos dados da carta (iasp_RegistrarDadosCarta) vão no MESMO conjunto de alterações
     OData ($batch changeset): os dois são gravados juntos ou nenhum é gravado.
  2. MeritCommandJournal.execute repassa `companion`.
  3. DirectMeritApproval.approve monta `companion` a partir da estimativa conferida
     (salário antes/depois na competência e cargo anterior do mês).
  4. Evolução salarial: coluna "Carta" (Imprimir carta / Pendente / Sem dados da aprovação).
"""
import hashlib
import sys

SHA_ORIGINAL = "cf491a0ee9f122f72ed0c59aac16a86882ead13eb8d3f21cb105ff2e3e6fd025"  # original lido no DEV

TROCAS = []

def troca(antigo, novo, nome):
    TROCAS.append((nome, antigo, novo))

# 1a. Assinatura de execute no serviço de comandos.
troca(
    "async function execute(operation,{humanConfirmed=false,reconciledForRetry=false,beforeDispatch=null}={}){",
    "async function execute(operation,{humanConfirmed=false,reconciledForRetry=false,beforeDispatch=null,companion=null}={}){",
    "servico.execute.assinatura")

# 1b. Envio: requisição simples ou lote atômico.
troca(
    "response=await request('/api/data/v9.2/'+data.command,{method:'POST',headers:{'Content-Type':'application/json','Accept':'application/json','OData-Version':'4.0','OData-MaxVersion':'4.0'},body:data.serialized});",
    "response=await dispatch(data,companion);",
    "servico.execute.envio")

# 1c. Funções do lote, antes de execute.
troca(
    "async function execute(operation,{humanConfirmed=false,reconciledForRetry=false,beforeDispatch=null,companion=null}={}){",
    r"""// Cartas: aprovação + registro dos dados da carta no MESMO conjunto de alterações ($batch).
// A resposta é convertida em uma Response equivalente à do comando isolado, para manter
// intactas a classificação de erros (recusado/incerto) e a leitura do saldo.
function letterBody(data,companion){if(data.kind!=='consume')throw Error('Dados da carta só acompanham a aprovação de movimento.');const p=JSON.parse(data.serialized);if(!companion||typeof companion!=='object')throw Error('Dados da carta inválidos.');const before=money(companion.SalarioAnterior),after=money(companion.SalarioNovo);if(!(before>0)||!(after>before))throw Error('Salários da carta inválidos.');const role=companion.CargoAnterior==null?null:String(companion.CargoAnterior).trim();if(role!==null&&role.length>200)throw Error('Cargo anterior excede 200 caracteres.');const b={PoliticaId:p.PolicyId,MovimentacaoId:p.MovementId,SolicitacaoId:p.RequestId,SalarioAnterior:before,SalarioNovo:after};if(role)b.CargoAnterior=role;return JSON.stringify(b);}
function batchPart(n,command,body,cs){return '--'+cs+'\r\nContent-Type: application/http\r\nContent-Transfer-Encoding: binary\r\nContent-ID: '+n+'\r\n\r\nPOST '+url.origin+'/api/data/v9.2/'+command+' HTTP/1.1\r\nContent-Type: application/json; charset=utf-8\r\nAccept: application/json\r\n\r\n'+body+'\r\n';}
function batchParts(text){const out=[],re=/HTTP\/1\.1 (\d{3})[^\r\n]*\r?\n([\s\S]*?)(?=\r?\n--(?:changeset|batch)response_|$)/g;let m;while((m=re.exec(text))){const seg=m[2],a=seg.indexOf('{'),z=seg.lastIndexOf('}');let json=null;if(a>=0&&z>a){try{json=JSON.parse(seg.slice(a,z+1));}catch(e){json=null;}}out.push({status:Number(m[1]),json});}return out;}
async function dispatch(data,companion){const headers={'Content-Type':'application/json','Accept':'application/json','OData-Version':'4.0','OData-MaxVersion':'4.0'};if(companion===null||companion===undefined)return request('/api/data/v9.2/'+data.command,{method:'POST',headers,body:data.serialized});
const letter=letterBody(data,companion),tag=crypto.randomUUID(),batch='batch_'+tag,cs='changeset_'+tag;const body='--'+batch+'\r\nContent-Type: multipart/mixed; boundary='+cs+'\r\n\r\n'+batchPart(1,data.command,data.serialized,cs)+batchPart(2,'iasp_RegistrarDadosCarta',letter,cs)+'--'+cs+'--\r\n--'+batch+'--\r\n';
const outer=await request('/api/data/v9.2/$batch',{method:'POST',headers:{'Content-Type':'multipart/mixed; boundary='+batch,'Accept':'application/json','OData-Version':'4.0','OData-MaxVersion':'4.0'},body});const keep={};try{for(const n of ['x-ms-service-request-id','req_id','x-ms-request-id']){const v=outer.headers?.get(n);if(v)keep[n]=v;}}catch(e){}
let parts=[];try{parts=batchParts(await outer.text());}catch(e){parts=[];}const failed=parts.find(x=>x.status<200||x.status>299);
if(failed)return new Response(JSON.stringify(failed.json||{}),{status:failed.status,headers:{...keep,'Content-Type':'application/json'}});
if(!outer.ok)return new Response('{}',{status:outer.status>=200&&outer.status<=599?outer.status:502,headers:keep});
// Sem as duas respostas confirmadas não há como afirmar o resultado: tratado como incerto.
if(parts.length!==2||!parts[0].json)return new Response('{}',{status:502,headers:keep});
return new Response(JSON.stringify(parts[0].json),{status:200,headers:{...keep,'Content-Type':'application/json'}});}
async function execute(operation,{humanConfirmed=false,reconciledForRetry=false,beforeDispatch=null,companion=null}={}){""",
    "servico.dispatch")

# 2. Diário repassa companion.
troca(
    "async function execute(handle,{humanConfirmed=false,reconciledForRetry=false}={}){const own=operations.get(handle);",
    "async function execute(handle,{humanConfirmed=false,reconciledForRetry=false,companion=null}={}){const own=operations.get(handle);",
    "diario.execute.assinatura")
troca(
    "result=await commands.execute(own.op,{humanConfirmed:true,reconciledForRetry,beforeDispatch:",
    "result=await commands.execute(own.op,{humanConfirmed:true,reconciledForRetry,companion,beforeDispatch:",
    "diario.execute.repasse")

# 3. Aprovação direta envia os dados conferidos.
troca(
    "costAttested:true});s.state='sending';\n    try{await journal.execute(s.op,{humanConfirmed:true});",
    "costAttested:true});s.state='sending';\n    try{await journal.execute(s.op,{humanConfirmed:true,companion:letterData(row,current)});",
    "aprovacao.companion")
troca(
    " function version(row){const m=/^W\\/\"([1-9][0-9]*)\"$/.exec(row?.['@odata.etag']||'');",
    " // Cartas: valores da conferência exibida a quem aprova (salário na competência, antes e depois).\n"
    " function letterData(row,estimate){if(!['Mérito','Promoção'].includes(row?.iasp_tipodemovimento))return null;const r2=v=>Math.round((v+Number.EPSILON)*100)/100,month=(estimate.months||[]).find(m=>m.month===String(row.iasp_competencia).slice(0,7));return {SalarioAnterior:r2(estimate.before),SalarioNovo:r2(estimate.after),CargoAnterior:row.iasp_tipodemovimento==='Promoção'?(month?.baseRole||null):null};}\n"
    " function version(row){const m=/^W\\/\"([1-9][0-9]*)\"$/.exec(row?.['@odata.etag']||'');",
    "aprovacao.letterData")
troca(
    "<p>Ariana, Ewerton, Renata ou Karen podem aprovar individualmente. Uma confirmação é suficiente.</p>",
    "<p>Ariana, Ewerton, Renata ou Karen podem aprovar individualmente. Uma confirmação é suficiente.</p><p class=\"small\">Em mérito e promoção, os salários desta conferência ficam registrados para a carta junto com a aprovação.</p>",
    "aprovacao.aviso")

# 4. Evolução salarial: coluna Carta.
troca(
    "<th>Cargo</th><th>Salário após ajuste</th></tr></thead>",
    "<th>Cargo</th><th>Salário após ajuste</th><th>Carta</th></tr></thead>",
    "evolucao.cabecalho")
troca(
    "r.role||'Não registrado',money(r.salary)])tr.append(el('td',v));body.append(tr);}if(!filtered.length){const tr=el('tr'),td=el('td','Nenhum registro neste filtro.');td.colSpan=6;",
    "r.role||'Não registrado',money(r.salary)])tr.append(el('td',v));tr.append(letterCell(s,r));body.append(tr);}if(!filtered.length){const tr=el('tr'),td=el('td','Nenhum registro neste filtro.');td.colSpan=7;",
    "evolucao.celula")
troca(
    " function host(prefix){const section=el('section',undefined,'salary-evolution');",
    r""" // Cartas: situação dos dados registrados na aprovação (somente leitura; sem acesso, mostra "—").
 async function letterStates(moves){const ids=moves.map(m=>m.iasp_movimentosalarialid).filter(C.guid),out=new Map();for(let i=0;i<ids.length;i+=25){const f=ids.slice(i,i+25).map(id=>'_iasp_movimentacaoid_value eq '+id).join(' or ');const r=await request('/api/data/v9.2/iasp_cartainstantaneos?$select=_iasp_movimentacaoid_value,iasp_situacao&$filter='+encodeURIComponent(f),{cache:'no-store'});if(r.status===403)return null;if(!r.ok)throw Error('Situação das cartas indisponível ('+r.status+').');for(const x of (await r.json()).value||[])out.set(x._iasp_movimentacaoid_value,x.iasp_situacao);}return out;}
 function letterCell(s,r){const td=el('td');if(r.origin!=='Sistema'||!C.guid(r.movementId)||!/^(m[eé]rito|promo[cç][aã]o)$/i.test(String(r.type||'').trim())||r.cancelled||r.sourceUnavailable||r.approvalActive===false){td.textContent='—';return td;}if(!s.letters){td.textContent=s.letters===null?'—':'Indisponível';return td;}const st=s.letters.get(r.movementId);if(st==='Completo'){const a=el('a','Imprimir carta');a.href='/WebResources/iasp_cartamovimento.html?id='+encodeURIComponent(r.movementId);a.target='_blank';a.rel='noopener noreferrer';td.append(a);}else td.textContent=st==='Pendente'?'Pendente':'Sem dados da aprovação';return td;}
 function host(prefix){const section=el('section',undefined,'salary-evolution');""",
    "evolucao.funcoes")
troca(
    "try{stamps=await receipts(moves);}catch(e){s.warning='Dados da aprovação não disponíveis: '+e.message;}",
    "try{stamps=await receipts(moves);}catch(e){s.warning='Dados da aprovação não disponíveis: '+e.message;}s.letters=undefined;try{s.letters=await letterStates(moves);}catch(e){s.letters=undefined;}",
    "evolucao.consulta")

def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    dados = open(sys.argv[1], "rb").read()
    sha = hashlib.sha256(dados).hexdigest()
    if sha != SHA_ORIGINAL:
        sys.exit("Original diferente do conferido (sha256 " + sha + "). Nada foi gerado.")
    texto = dados.decode("utf-8")
    for nome, antigo, novo in TROCAS:
        n = texto.count(antigo)
        if n != 1:
            sys.exit("Trecho '" + nome + "' encontrado " + str(n) + " vez(es). Nada foi gerado.")
        texto = texto.replace(antigo, novo)
    open(sys.argv[2], "w", encoding="utf-8", newline="").write(texto)
    print("ok", len(TROCAS), "trocas; sha256 original", sha)


if __name__ == "__main__":
    main()
