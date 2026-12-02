-- Para quem criou o banco ANTES de 02/12/2026: troca os planos pelos da landing page + Demo.
-- Quem cria o banco do zero com perg_modelo_banco.sql não precisa rodar este arquivo (a API cadastra os planos).

-- 1. Colunas novas
ALTER TABLE planos
    ADD COLUMN codigo        varchar(20) UNIQUE,                 -- standard, professional, enterprise, demo
    ADD COLUMN sob_consulta  boolean  NOT NULL DEFAULT false,    -- Enterprise: contratado com o comercial
    ADD COLUMN ordem         smallint NOT NULL DEFAULT 0;        -- ordem dos cards na tela

-- 2. Planos novos
INSERT INTO planos (nome, codigo, preco_mensal, limite_pedidos_mes, sob_consulta, ordem) VALUES
    ('Standard',     'standard',     299.00, 500,  false, 1),
    ('Professional', 'professional', 699.00, 5000, false, 2),
    ('Enterprise',   'enterprise',   0.00,   NULL, true,  3),
    ('Demo',         'demo',         0.00,   NULL, false, 4);

-- 3. Lojas que estão nos planos antigos passam para o equivalente novo
UPDATE assinaturas a
SET plano_id = novo.id, atualizado_em = now()
FROM planos antigo
JOIN planos novo ON novo.codigo = CASE antigo.nome
    WHEN 'Grátis'       THEN 'demo'
    WHEN 'Essencial'    THEN 'standard'
    WHEN 'Profissional' THEN 'professional'
    WHEN 'Empresarial'  THEN 'enterprise'
END
WHERE a.plano_id = antigo.id
  AND antigo.codigo IS NULL
  AND a.status <> 3;

-- 4. Planos antigos saem da tela (continuam no banco por causa do histórico das assinaturas)
UPDATE planos SET ativo = false WHERE codigo IS NULL;
