namespace Komunidad.Application.Tenancy;

public sealed record MonthlyBoardPack(string AssociationName, DateOnly Month, DateOnly Through, DateOnly PreparedOn,
    long GrossCollectionsCentavos, long CollectionAdjustmentsCentavos, long ApprovedExpensesCentavos,
    bool HasApprovedBudget, IReadOnlyList<BoardPackBudgetLine> BudgetLines, BoardPackOpenItems OpenItems)
{
    public long NetCollectionsCentavos => GrossCollectionsCentavos + CollectionAdjustmentsCentavos;
}

public sealed record BoardPackBudgetLine(string Fund, string Category, long BudgetCentavos, long ActualCentavos);

public sealed record BoardPackOpenItems(int Deposits, int Disputes, int Expenses, int Budgets, int Settings);
