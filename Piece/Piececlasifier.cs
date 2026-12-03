
using System;

// 駒の種類を定義
public enum PieceType
{
    None,
    King,
    Queen,
    Rook,
    Bishop,
    Knight,
    Pawn
}

// 駒の種類と色を判別するクラス
public static class PieceClassifier
{
    public static bool TryIdentify(
        char symbol,
        out PieceType type,
        out PlayerColor color)
    {
        type = PieceType.None;
        color = PlayerColor.White;

        // 駒が存在しない場合
        if (symbol == '.')
        {
            return false;
        }

        // 大文字なら白、小文字なら黒
        if (char.IsUpper(symbol))
        {
            color = PlayerColor.White;
        }
        else
        {
            color = PlayerColor.Black;
        }

        // 駒の種類を判別
        switch (char.ToUpperInvariant(symbol))
        {
            case 'K':
                type = PieceType.King;
                break;

            case 'Q':
                type = PieceType.Queen;
                break;

            case 'R':
                type = PieceType.Rook;
                break;

            case 'B':
                type = PieceType.Bishop;
                break;

            case 'N':
                type = PieceType.Knight;
                break;

            case 'P':
                type = PieceType.Pawn;
                break;

            default:
                return false;
        }

        return true;
    }
}
