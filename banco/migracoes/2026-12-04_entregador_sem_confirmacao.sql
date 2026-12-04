-- Para quem criou o banco ANTES de 04/12/2026: o entregador pode ser aprovado sem confirmar o celular
-- (o SMS ainda não está em produção). Continua exigindo o aceite dos termos.
-- Quem cria o banco do zero com perg_modelo_banco.sql não precisa rodar este arquivo.

ALTER TABLE entregadores DROP CONSTRAINT ck_entregadores_ativo;
ALTER TABLE entregadores ADD CONSTRAINT ck_entregadores_ativo
    CHECK (status <> 'ativo' OR termos_aceitos_em IS NOT NULL);
