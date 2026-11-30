using Microsoft.AspNetCore.Identity;
using Perg.Api.Applications.Autenticacao;
using Perg.Api.Applications.Roteamento;
using Perg.Api.Contexts.Conversores;
using Perg.Api.Domains;
using Perg.Api.Domains.Enums;
using Perg.Api.DTOs.EntregadoresDto;
using Perg.Api.Exceptions;
using Perg.Api.Interfaces;
using Perg.Api.Applications.Comum;

namespace Perg.Api.Applications.Services
{
    public class EntregadorService
    {
        private const string VersaoTermos = "2026-11";

        private readonly IEntregadorRepository _repository;
        private readonly IPasswordHasher<Entregador> _passwordHasher;
        private readonly GeradorTokenJwt _geradorToken;
        private readonly IPosicaoAtualCache _posicoes;
        private readonly IConfiguration _config;

        public EntregadorService(IEntregadorRepository repository, IPasswordHasher<Entregador> passwordHasher, GeradorTokenJwt geradorToken, IPosicaoAtualCache posicoes, IConfiguration config)
        {
            _repository = repository;
            _passwordHasher = passwordHasher;
            _geradorToken = geradorToken;
            _posicoes = posicoes;
            _config = config;
        }

        public LerEntregadorDto Cadastrar(CadastrarEntregadorDto dto)
        {
            string cpf = Formatos.SomenteDigitos(dto.Cpf);
            string telefone = Formatos.SomenteDigitos(dto.Telefone);
            string email = dto.Email.Trim().ToLowerInvariant();
            string? placa = string.IsNullOrWhiteSpace(dto.Veiculo.Placa)
                ? null
                : new string(dto.Veiculo.Placa.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(dto.Nome)) throw new DomainException("Nome é obrigatório.");
            if (!CpfValido(cpf)) throw new DomainException("CPF inválido.");
            if (telefone.Length < 10 || telefone.Length > 11) throw new DomainException("Celular inválido.");
            if (!email.Contains('@')) throw new DomainException("E-mail inválido.");
            if (dto.Senha.Length < 8) throw new DomainException("A senha precisa ter pelo menos 8 caracteres.");
            if (!dto.AceitouTermos) throw new DomainException("É preciso aceitar os termos de uso.");

            if (Formatos.SomenteDigitos(dto.Cep).Length != 8
                || string.IsNullOrWhiteSpace(dto.Logradouro) || string.IsNullOrWhiteSpace(dto.Numero)
                || string.IsNullOrWhiteSpace(dto.Bairro) || string.IsNullOrWhiteSpace(dto.Cidade)
                || dto.Uf.Trim().Length != 2)
            {
                throw new DomainException("Endereço incompleto.");
            }

            if (!Enum.IsDefined(dto.Veiculo.Tipo)) throw new DomainException("Tipo de veículo inválido.");
            if (dto.Veiculo.Tipo != TipoVeiculo.Bike && placa == null) throw new DomainException("Informe a placa do veículo.");
            if (placa != null && placa.Length != 7) throw new DomainException("Placa inválida.");

            if (_repository.CpfExiste(cpf)) throw new DomainException("Já existe um cadastro com esse CPF.");
            if (_repository.TelefoneExiste(telefone)) throw new DomainException("Já existe um cadastro com esse celular.");
            if (_repository.EmailExiste(email)) throw new DomainException("Já existe um cadastro com esse e-mail.");
            if (placa != null && _repository.PlacaExiste(placa)) throw new DomainException("Essa placa já está cadastrada.");

            var entregador = new Entregador
            {
                Id = Guid.CreateVersion7(),
                Nome = dto.Nome.Trim(),
                Cpf = cpf,
                Telefone = telefone,
                Email = email,
                Cep = Formatos.SomenteDigitos(dto.Cep),
                Logradouro = dto.Logradouro.Trim(),
                Numero = dto.Numero.Trim(),
                Complemento = dto.Complemento,
                Bairro = dto.Bairro.Trim(),
                Cidade = dto.Cidade.Trim(),
                Uf = dto.Uf.Trim().ToUpperInvariant(),
                ChavePix = dto.ChavePix,
                TermosVersao = VersaoTermos,
                TermosAceitosEm = DateTime.UtcNow,
                Status = StatusEntregador.EmAnalise
            };
            entregador.SenhaHash = _passwordHasher.HashPassword(entregador, dto.Senha);

            var veiculo = new Veiculo
            {
                Id = Guid.CreateVersion7(),
                EntregadorId = entregador.Id,
                Tipo = dto.Veiculo.Tipo,
                Placa = placa,
                Modelo = dto.Veiculo.Modelo,
                CapacidadeKg = ParametrosVeiculo.CapacidadeKg(dto.Veiculo.Tipo),
                CapacidadeVolumes = ParametrosVeiculo.CapacidadeVolumes(dto.Veiculo.Tipo),
                Ativo = true
            };

            _repository.Cadastrar(entregador, veiculo);
            entregador.VeiculoAtual = veiculo;

            return ParaDto(entregador);
        }

        public string Login(LoginEntregadorDto dto)
        {
            Entregador? entregador = _repository.ObterPorLogin(Formatos.SomenteDigitos(dto.Login));

            if (entregador == null
                || _passwordHasher.VerifyHashedPassword(entregador, entregador.SenhaHash, dto.Senha) == PasswordVerificationResult.Failed)
            {
                throw new DomainException("CPF/celular ou senha inválidos.");
            }

            // Em análise entra, mas só para enviar documentos e ver o perfil (o middleware limita as rotas)
            if (entregador.Status != StatusEntregador.Ativo && entregador.Status != StatusEntregador.EmAnalise)
            {
                throw new DomainException("Seu acesso está desativado. Fale com o suporte.");
            }

            return _geradorToken.GerarTokenEntregador(entregador);
        }

        public LerEntregadorDto ObterPerfil(Guid id)
        {
            Entregador entregador = _repository.ObterPorId(id)
                ?? throw new DomainException("Entregador não encontrado.");

            return ParaDto(entregador);
        }

        // Tela "Meu perfil" do app: dados, veículo, desempenho e documentos numa chamada só
        public LerPerfilEntregadorDto ObterPerfilCompleto(Guid id)
        {
            Entregador entregador = _repository.ObterPorId(id)
                ?? throw new DomainException("Entregador não encontrado.");

            // A view só traz entregadores ativos; em análise ainda não tem entregas nem nota
            VwEntregadorRede? indicadores = _repository.ObterIndicadores(id);
            long entregas = indicadores?.TotalEntregas ?? 0;
            long falhas = indicadores?.TotalFalhas ?? 0;

            DateOnly hoje = DateOnly.FromDateTime(DateTime.UtcNow);
            List<DocumentoPerfilDto> documentos = _repository.ListarDocumentos(id)
                .Select(d => new DocumentoPerfilDto
                {
                    Tipo = d.Tipo,
                    Status = d.Status,
                    Categoria = d.Categoria,
                    Validade = d.Validade,
                    Vencido = d.Validade.HasValue && d.Validade.Value < hoje,
                    MotivoRejeicao = d.MotivoRejeicao
                })
                .ToList();

            bool cnhVerificada = documentos.Any(d => d.Tipo == TipoDocumento.Cnh && d.Status == StatusDocumento.Aprovado && !d.Vencido);
            Veiculo? veiculo = entregador.VeiculoAtual;

            return new LerPerfilEntregadorDto
            {
                Id = entregador.Id,
                Nome = entregador.Nome,
                FotoChave = entregador.FotoChave,
                Telefone = entregador.Telefone,
                Email = entregador.Email,
                Status = entregador.Status,
                MembroDesde = entregador.AprovadoEm ?? entregador.CriadoEm,
                Veiculo = veiculo == null ? null : new VeiculoPerfilDto
                {
                    Tipo = veiculo.Tipo,
                    Placa = veiculo.Placa,
                    Modelo = veiculo.Modelo,
                    Verificado = veiculo.Verificado
                },
                TotalEntregas = entregas,
                TotalFalhas = falhas,
                TaxaSucesso = entregas + falhas == 0 ? null : Math.Round((decimal)entregas / (entregas + falhas), 3),
                NotaMedia = indicadores?.NotaMedia,
                TotalAvaliacoes = indicadores?.TotalAvaliacoes ?? 0,
                TempoAceiteMedioMin = indicadores?.TempoAceiteMedioS is decimal s ? (int)Math.Max(1, Math.Round(s / 60)) : null,
                CnhVerificada = cnhVerificada,
                Verificado = cnhVerificada && (veiculo?.Verificado ?? false),
                Documentos = documentos
            };
        }

        public List<LerEntregadorRedeDto> ListarRede(TipoVeiculo? tipo, bool somenteFavoritos, Guid empresaId)
        {
            HashSet<Guid> favoritos = _repository.ListarFavoritosIds().ToHashSet();
            Dictionary<Guid, (long Entregues, long Falhas, DateTime? UltimaEntrega)> comLoja = _repository.ContarEntregasDaLoja();
            HashSet<Guid> emJornada = _repository.ListarComJornadaAberta();
            Dictionary<Guid, Guid> rotaAtual = _repository.ListarEmpresaDaRotaAtual();
            Origem? origem = _repository.ObterOrigemPadrao();

            return _repository.ListarRede(tipo)
                .Where(e => e.Id.HasValue && (!somenteFavoritos || favoritos.Contains(e.Id.Value)))
                .Select(e =>
                {
                    long entregas = e.TotalEntregas ?? 0;
                    long falhas = e.TotalFalhas ?? 0;
                    (long Entregues, long Falhas, DateTime? UltimaEntrega) loja = comLoja.GetValueOrDefault(e.Id!.Value);

                    bool favorito = favoritos.Contains(e.Id.Value);
                    double? km = DistanciaEntregador.KmAte(_posicoes.Obter(e.Id.Value), origem);

                    // Mesma regra das ofertas: disponível = receberia a oferta da loja agora
                    SituacaoEntregadorRede situacao = rotaAtual.TryGetValue(e.Id.Value, out Guid empresaDaRota)
                        ? (empresaDaRota == empresaId ? SituacaoEntregadorRede.EmRota : SituacaoEntregadorRede.OutraLoja)
                        : !emJornada.Contains(e.Id.Value) ? SituacaoEntregadorRede.Offline
                        : DistanciaEntregador.NoRaio(km, favorito, _config) ? SituacaoEntregadorRede.Disponivel
                        : SituacaoEntregadorRede.Longe;

                    return new LerEntregadorRedeDto
                    {
                        Id = e.Id!.Value,
                        Nome = e.Nome ?? string.Empty,
                        FotoChave = e.FotoChave,
                        VeiculoTipo = e.VeiculoTipo == null ? null : ConversorEnumSnakeCase<TipoVeiculo>.ParaEnum(e.VeiculoTipo),
                        VeiculoPlaca = e.VeiculoPlaca,
                        VeiculoVerificado = e.VeiculoVerificado ?? false,
                        CnhVerificada = e.CnhVerificada ?? false,
                        TotalEntregas = entregas,
                        TaxaSucesso = entregas + falhas == 0 ? null : Math.Round((decimal)entregas / (entregas + falhas), 3),
                        NotaMedia = e.NotaMedia,
                        TotalAvaliacoes = e.TotalAvaliacoes ?? 0,
                        TempoAceiteMedioS = e.TempoAceiteMedioS,
                        Favorito = favorito,
                        EntregasComLoja = loja.Entregues,
                        UltimaEntregaComLoja = loja.UltimaEntrega,
                        TaxaSucessoComLoja = loja.Entregues + loja.Falhas == 0
                            ? null
                            : Math.Round((decimal)loja.Entregues / (loja.Entregues + loja.Falhas), 3),
                        Situacao = situacao,
                        DistanciaOrigemKm = situacao == SituacaoEntregadorRede.Offline || km == null ? null : Math.Round((decimal)km.Value, 1)
                    };
                })
                .ToList();
        }

        public void Favoritar(Guid entregadorId, Guid empresaId)
        {
            Entregador entregador = _repository.ObterPorId(entregadorId)
                ?? throw new DomainException("Entregador não encontrado.");

            if (entregador.Status != StatusEntregador.Ativo)
            {
                throw new DomainException("Só é possível favoritar entregadores ativos.");
            }

            if (_repository.ObterFavorito(entregadorId) != null)
            {
                return;
            }

            _repository.AdicionarFavorito(new EmpresaFavorito
            {
                EmpresaId = empresaId,
                EntregadorId = entregadorId
            });
        }

        public void Desfavoritar(Guid entregadorId)
        {
            EmpresaFavorito? favorito = _repository.ObterFavorito(entregadorId);
            if (favorito != null)
            {
                _repository.RemoverFavorito(favorito);
            }
        }

        private static LerEntregadorDto ParaDto(Entregador entregador)
        {
            return new LerEntregadorDto
            {
                Id = entregador.Id,
                Nome = entregador.Nome,
                Telefone = entregador.Telefone,
                Email = entregador.Email,
                Status = entregador.Status,
                TelefoneConfirmado = entregador.TelefoneConfirmado,
                VeiculoTipo = entregador.VeiculoAtual?.Tipo,
                VeiculoPlaca = entregador.VeiculoAtual?.Placa
            };
        }

        private static bool CpfValido(string cpf)
        {
            if (cpf.Length != 11 || cpf.Distinct().Count() == 1)
            {
                return false;
            }

            int Digito(int tamanho)
            {
                int soma = 0;
                for (int i = 0; i < tamanho; i++)
                {
                    soma += (cpf[i] - '0') * (tamanho + 1 - i);
                }
                int resto = soma % 11;
                return resto < 2 ? 0 : 11 - resto;
            }

            return Digito(9) == cpf[9] - '0' && Digito(10) == cpf[10] - '0';
        }
    }
}
