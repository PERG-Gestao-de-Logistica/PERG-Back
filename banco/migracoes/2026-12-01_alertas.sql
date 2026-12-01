-- Para quem criou o banco ANTES de 01/12/2026: acrescenta os alertas do backoffice.
-- Quem cria o banco do zero com perg_modelo_banco.sql não precisa rodar este arquivo.
CREATE TABLE alertas (
    id                 uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    chave              varchar(60)  NOT NULL,              -- regra que abriu (ex.: api_latencia)
    severidade         varchar(20)  NOT NULL CHECK (severidade IN ('critico','alto','medio','baixo')),
    titulo             varchar(150) NOT NULL,
    descricao          text,
    origem             varchar(60)  NOT NULL,              -- ex.: API, Fila de eventos, Webhooks
    status             varchar(20)  NOT NULL DEFAULT 'aberto'
                       CHECK (status IN ('aberto','investigando','mitigando','resolvido')),
    empresas_afetadas  integer,
    atribuido_a        uuid         REFERENCES administradores(id),
    criado_em          timestamptz  NOT NULL DEFAULT now(),
    atualizado_em      timestamptz  NOT NULL DEFAULT now(),
    resolvido_em       timestamptz
);
-- Só um alerta em aberto por regra
CREATE UNIQUE INDEX ux_alertas_chave_aberta ON alertas (chave) WHERE status <> 'resolvido';
CREATE INDEX ix_alertas_criado_em ON alertas (criado_em DESC);

-- Linha do tempo de cada alerta
CREATE TABLE alerta_eventos (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    alerta_id         uuid        NOT NULL REFERENCES alertas(id) ON DELETE CASCADE,
    descricao         text        NOT NULL,
    administrador_id  uuid        REFERENCES administradores(id),   -- null = o sistema
    ocorrido_em       timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_alerta_eventos_alerta ON alerta_eventos (alerta_id, ocorrido_em);
