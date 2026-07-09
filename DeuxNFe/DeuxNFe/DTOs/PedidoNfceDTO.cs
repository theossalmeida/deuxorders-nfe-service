namespace DeuxNFe.DTOs;

public record PedidoNfceDTO(
    string PedidoId,
    decimal ValorTotal,
    List<ItemNfceDTO> Itens
);

public record ItemNfceDTO(
    string Codigo,
    string Descricao,
    int Quantidade,
    decimal PrecoUnitario,
    string Ncm
);