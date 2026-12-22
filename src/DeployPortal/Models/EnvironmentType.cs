namespace DeployPortal.Models;

/// <summary>
/// Risk tier of a target environment. Drives confirmation strength on deploy
/// (Prod requires typing the environment name) and the chip shown in pickers.
/// Stored as int: append new values at the end only.
/// </summary>
public enum EnvironmentType
{
    Unknown = 0,
    Dev = 1,
    Uat = 2,
    Prod = 3
}
