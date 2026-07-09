namespace DeuxNFe.DTOs;

public record PedidoNfceDTO(
    string PedidoId,
    int NfNumero,
    decimal ValorTotal,
    FormaPagamentoDTO FormaPagamento,
    List<ItemNfceDTO> Itens
);

public record ItemNfceDTO(
    string Codigo,
    string Descricao,
    decimal Quantidade,
    decimal PrecoUnitario,
    string Ncm,
    string Unidade = "UN"
);

public enum FormaPagamentoDTO
{
    Dinheiro      = 1,
    CartaoCredito = 3,
    CartaoDebito  = 4,
    Pix           = 17
}

public record NfceResultadoDTO(
    string Xml,
    string PdfBase64,
    string QrCodeUrl
);
