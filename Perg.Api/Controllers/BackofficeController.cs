using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Perg.Api.Applications.Autenticacao;
using Perg.Api.Applications.Services;
using Perg.Api.Domains.Enums;
using Perg.Api.DTOs;
using Perg.Api.DTOs.BackofficeDto;
using Perg.Api.Exceptions;
using Microsoft.AspNetCore.RateLimiting;

namespace Perg.Api.Controllers
{
    // Painel interno do Perg (equipe Perg). Token de loja ou de entregador não entra aqui.
    [Route("api/backoffice")]
    [ApiController]
    [Authorize(Policy = PoliticasAcesso.Backoffice)]
    public class BackofficeController : ControllerBase
    {
        private readonly BackofficeService _service;
        private readonly MonitoramentoService _monitoramento;
        private readonly AlertaService _alertas;

        public BackofficeController(BackofficeService service, MonitoramentoService monitoramento, AlertaService alertas)
        {
            _service = service;
            _monitoramento = monitoramento;
            _alertas = alertas;
        }

        [HttpPost("login")]
        [EnableRateLimiting(LimitesTentativas.Acesso)]
        [AllowAnonymous]
        public ActionResult Login(LoginAdministradorDto dto)
        {
            try
            {
                var (token, trocarSenha) = _service.Login(dto);
                return Ok(new { mensagem = "Login realizado com sucesso!", token, trocarSenha });
            }
            catch (DomainException ex)
            {
                return Unauthorized(new { mensagem = ex.Message });
            }
        }

        // Quem está logado (menu do painel)
        [HttpGet("eu")]
        public ActionResult ObterEu()
        {
            return Executar(() => Ok(_service.ObterAdministradorLogado(User.ObterAdministradorId())), naoEncontrado: true);
        }

        [HttpPut("eu/senha")]
        public ActionResult TrocarSenha(TrocarSenhaAdministradorDto dto)
        {
            return Executar(() =>
            {
                _service.TrocarSenha(User.ObterAdministradorId(), dto);
                return Ok(new { mensagem = "Senha alterada com sucesso!" });
            });
        }

        // Fila de análise: ?status=EmAnalise (mais antigos primeiro). Busca por nome, e-mail, CPF ou celular.
        [HttpGet("entregadores")]
        public ActionResult<List<LerEntregadorResumoBackofficeDto>> ListarEntregadores([FromQuery] StatusEntregador? status, [FromQuery] string? busca)
        {
            return Ok(_service.ListarEntregadores(status, busca));
        }

        // Totais das abas da fila (Em análise / Ativos / Suspensos)
        [HttpGet("entregadores/contagem")]
        public ActionResult<ContagemEntregadoresBackofficeDto> ContarEntregadores()
        {
            return Ok(_service.ContarEntregadores());
        }

        [HttpGet("entregadores/{id:guid}")]
        public ActionResult ObterEntregador(Guid id)
        {
            return Executar(() => Ok(_service.ObterEntregador(id)), naoEncontrado: true);
        }

        [HttpPost("entregadores/{id:guid}/aprovar")]
        public ActionResult AprovarEntregador(Guid id)
        {
            return Executar(() => Ok(new { mensagem = "Cadastro aprovado. O entregador foi avisado por e-mail.", entregador = _service.AprovarEntregador(id, User.ObterAdministradorId()) }));
        }

        [HttpPost("entregadores/{id:guid}/reprovar")]
        public ActionResult ReprovarEntregador(Guid id, MotivoDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Cadastro reprovado. O entregador recebeu o motivo por e-mail.", entregador = _service.ReprovarEntregador(id, dto) }));
        }

        [HttpPost("entregadores/{id:guid}/suspender")]
        public ActionResult SuspenderEntregador(Guid id, MotivoDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Entregador suspenso.", entregador = _service.SuspenderEntregador(id, dto) }));
        }

        [HttpPost("entregadores/{id:guid}/reativar")]
        public ActionResult ReativarEntregador(Guid id)
        {
            return Executar(() => Ok(new { mensagem = "Entregador reativado.", entregador = _service.ReativarEntregador(id) }));
        }

        [HttpGet("documentos/{id:guid}/arquivo")]
        public ActionResult BaixarArquivo(Guid id)
        {
            return Executar(() =>
            {
                var (conteudo, tipo) = _service.AbrirArquivoDocumento(id);
                return File(conteudo, tipo);
            }, naoEncontrado: true);
        }

        [HttpPost("documentos/{id:guid}/aprovar")]
        public ActionResult AprovarDocumento(Guid id)
        {
            return Executar(() => Ok(new { mensagem = "Documento aprovado.", documento = _service.AprovarDocumento(id, User.ObterAdministradorId()) }));
        }

        [HttpPost("documentos/{id:guid}/rejeitar")]
        public ActionResult RejeitarDocumento(Guid id, MotivoDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Documento rejeitado. O entregador recebeu o motivo por e-mail.", documento = _service.RejeitarDocumento(id, dto, User.ObterAdministradorId()) }));
        }

        // Tela Processamento: filas internas (eventos, roteirização, webhooks, importações) e entradas/saídas na última hora
        [HttpGet("processamento")]
        public ActionResult<ProcessamentoDto> ObterProcessamento()
        {
            return Ok(_monitoramento.ObterProcessamento());
        }

        // Tela Tráfego e API: requisições, latência p95, erros e endpoints mais chamados (periodo=1h, 6h ou 24h)
        [HttpGet("trafego")]
        public ActionResult<TrafegoDto> ObterTrafego([FromQuery] string? periodo)
        {
            return Ok(_monitoramento.ObterTrafego(periodo));
        }

        // Visão geral: status de cada serviço (banco, Redis, Kafka, workers, notificações, armazenamento)
        [HttpGet("servicos")]
        public ActionResult<StatusServicosDto> ObterServicos()
        {
            return Ok(_monitoramento.ObterServicos());
        }

        // Visão geral: empresas que pedem atenção (pagamento em atraso, uso caindo, limite do plano, pico de requisições)
        // e os totais do card "N empresas sem problemas"
        [HttpGet("empresas/atencao")]
        public ActionResult<EmpresasAtencaoDto> ObterEmpresasAtencao()
        {
            return Ok(_monitoramento.ObterEmpresasAtencao());
        }

        // Tela de empresas: todas as lojas com plano, assinatura, pedidos (hoje, mês, total), uso do plano e requisições 24 h.
        // ?busca=&status=Ativa|Suspensa|Cancelada&plano=standard|professional|enterprise|demo&ordem=pedidos|uso|requisicoes|nome|recentes&pagina=&tamanhoPagina=
        [HttpGet("empresas")]
        public ActionResult<ListaPaginadaDto<EmpresaBackofficeDto>> ListarEmpresas([FromQuery] FiltroEmpresasBackofficeDto filtro)
        {
            return Ok(_monitoramento.ListarEmpresas(filtro));
        }

        // KPIs da tela de empresas: totais de empresas, pedidos (hoje, mês, total), requisições 24 h, receita estimada e empresas por plano
        [HttpGet("empresas/resumo")]
        public ActionResult<ResumoEmpresasBackofficeDto> ObterResumoEmpresas()
        {
            return Ok(_monitoramento.ObterResumoEmpresas());
        }

        // Barra de busca do cabeçalho: pedidos de todas as lojas (número, id externo, cliente ou id) e empresas (nome ou CNPJ)
        [HttpGet("busca")]
        public ActionResult<ResultadoBuscaDto> Buscar([FromQuery] string? q)
        {
            return Executar(() => Ok(_service.Buscar(q)));
        }

        // Tela Alertas e "Alertas recentes" da visão geral. situacao = abertos (padrão), resolvidos ou todos
        [HttpGet("alertas")]
        public ActionResult<ListaAlertasDto> ListarAlertas([FromQuery] string? situacao, [FromQuery] int? limite)
        {
            return Ok(_alertas.Listar(situacao, limite));
        }

        [HttpGet("alertas/{id:guid}")]
        public ActionResult ObterAlerta(Guid id)
        {
            return Executar(() => Ok(_alertas.Obter(id)), naoEncontrado: true);
        }

        // Investigando / Mitigando / Resolvido (ou Aberto para reabrir), com comentário opcional
        [HttpPatch("alertas/{id:guid}/status")]
        public ActionResult AtualizarStatusAlerta(Guid id, AtualizarStatusAlertaDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Status do alerta atualizado.", alerta = _alertas.AtualizarStatus(id, dto, User.ObterAdministradorId()) }));
        }

        [HttpPatch("alertas/{id:guid}/atribuir")]
        public ActionResult AtribuirAlerta(Guid id, AtribuirAlertaDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Responsável atualizado.", alerta = _alertas.Atribuir(id, dto, User.ObterAdministradorId()) }));
        }

        [HttpPost("alertas/{id:guid}/comentarios")]
        public ActionResult ComentarAlerta(Guid id, ComentarioAlertaDto dto)
        {
            return Executar(() => Ok(new { mensagem = "Comentário adicionado.", alerta = _alertas.Comentar(id, dto, User.ObterAdministradorId()) }));
        }

        [HttpGet("administradores")]
        public ActionResult<List<LerAdministradorDto>> ListarAdministradores()
        {
            return Ok(_service.ListarAdministradores());
        }

        [HttpPost("administradores")]
        public ActionResult CriarAdministrador(CriarAdministradorDto dto)
        {
            return Executar(() =>
            {
                var (administrador, emailEnviado, senhaTemporaria) = _service.CriarAdministrador(dto);
                return StatusCode(201, new
                {
                    mensagem = emailEnviado
                        ? "Administrador criado. A senha provisória foi enviada por e-mail."
                        : "Administrador criado, mas o e-mail não foi enviado. Passe a senha provisória para ele.",
                    administrador,
                    emailEnviado,
                    senhaTemporaria
                });
            });
        }

        [HttpPatch("administradores/{id:guid}/desativar")]
        public ActionResult DesativarAdministrador(Guid id)
        {
            return Executar(() => Ok(new { mensagem = "Administrador desativado.", administrador = _service.DefinirAtivoAdministrador(id, false, User.ObterAdministradorId()) }));
        }

        [HttpPatch("administradores/{id:guid}/reativar")]
        public ActionResult ReativarAdministrador(Guid id)
        {
            return Executar(() => Ok(new { mensagem = "Administrador reativado.", administrador = _service.DefinirAtivoAdministrador(id, true, User.ObterAdministradorId()) }));
        }

        private ActionResult Executar(Func<ActionResult> acao, bool naoEncontrado = false)
        {
            try
            {
                return acao();
            }
            catch (DomainException ex)
            {
                return naoEncontrado ? NotFound(new { mensagem = ex.Message }) : BadRequest(new { mensagem = ex.Message });
            }
        }
    }
}
