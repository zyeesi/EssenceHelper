namespace EssenceHelper;
internal static class GameOffsets
{
    /// <summary>
    /// Monolith component: std::vector (begin, end, capacity) of 16-byte dat references (row, file) into
    /// Data/Balance/Essences.dat, in label order. An Essences row starts with its BaseItemType reference (row, file) into
    /// BaseItemTypes.dat. Dat rows are packed, so these row addresses aren't 8-aligned.
    /// </summary>
    public const int MonolithEssences = 0xC8;

    /// <summary>
    /// Monolith component: uint32 entity id of the sealed monster. It survives a Vaal and the release (the released
    /// monster is the same entity). The uint32 before it reads 0x101 while sealed, 0x104 once released.
    /// </summary>
    public const int MonolithMonsterId = 0x104;

    /// <summary>Element of an Atlas Masters passive: int32 state, see AtlasMasters.Allocated.</summary>
    public const int AtlasMasterState = 0x500;

    /// <summary>Element of an Atlas Masters passive: the address of its data row, which starts with the address of its Id.</summary>
    public const int AtlasMasterRow = 0x508;

    /// <summary>Data row of an Atlas Masters passive: int64 count, then the address of that many 16-byte references to Stats rows.</summary>
    public const int AtlasMasterRowStats = 0x28;

    /// <summary>Data row of an Atlas Masters passive: int64 count, then the address of that many int32 values, one per stat.</summary>
    public const int AtlasMasterRowValues = 0x38;
}
