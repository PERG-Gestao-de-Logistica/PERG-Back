-- Para quem criou o banco ANTES de 02/12/2026: valor declarado da mercadoria no pedido (opcional).
-- Quem cria o banco do zero com perg_modelo_banco.sql não precisa rodar este arquivo.

ALTER TABLE pedidos
    ADD COLUMN valor_declarado numeric(12,2) CHECK (valor_declarado >= 0);
