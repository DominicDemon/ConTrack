var builder = WebApplication.CreateBuilder(args);

// The only host: the internal workspace (/api/internal) and the customer portal (/api/customer) on the Master database.
await ContractManagement.API.Internal.InternalHost.Run(builder, args);
