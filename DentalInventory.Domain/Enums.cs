namespace DentalInventory.Domain;

public enum TransactionType
{
    Ulaz = 0,   // nabavka / prijem robe
    Izlaz = 1   // trošenje
}

public enum StockStatus
{
    Ok = 0,
    Nisko = 1,
    Nema = 2
}