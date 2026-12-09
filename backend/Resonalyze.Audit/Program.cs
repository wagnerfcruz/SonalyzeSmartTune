using Resonalyze.Audit;

// The audit CLI's entry point (Req. 24.1): it only forwards the arguments and the standard streams to AuditCommand,
// so the whole behaviour is testable without launching a process.
return AuditCommand.Run(args, Console.Out, Console.Error);