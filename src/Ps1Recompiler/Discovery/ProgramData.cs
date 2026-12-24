using Recompiler.Core;

namespace Ps1Recompiler.Discovery;

public abstract record DataFinding;

public sealed record FieldGroup(IReadOnlyList<StorageField> Fields) : DataFinding;

public sealed record LooseField(StorageField Field) : DataFinding;

public sealed record IndexedTable(uint Address, int Stride, int Width, bool Written, IReadOnlyList<uint> Functions) : DataFinding;

public sealed record AmountUpdate(RegisterUpdate Update) : DataFinding;

public sealed record ProgramData(IReadOnlyList<FieldGroup> Groups, IReadOnlyList<StorageField> Loose, IReadOnlyList<IndexedTable> Tables,
    IReadOnlyList<RegisterUpdate> Updates);
