using CarCareTracker.Filter;
using CarCareTracker.Helper;
using CarCareTracker.Models;
using Microsoft.AspNetCore.Mvc;

namespace CarCareTracker.Controllers;

public partial class APIController
{
    [HttpGet("/api/vehicle/insurancerecords")]
    [TypeFilter(typeof(APIKeyFilter))]
    public IActionResult InsuranceRecords(int vehicleId)
    {
        var error = CheckComplianceAccess(vehicleId, HouseholdPermission.View);
        if (error != null) return error;
        var today = DateOnly.FromDateTime(DateTime.Today);
        return Json(_insuranceRecordDataAccess.GetInsuranceRecordsByVehicleId(vehicleId)
            .OrderByDescending(x => x.ExpiryDate).ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id, x.VehicleId, x.PolicyNumber, x.InsurerName, PolicyType = x.PolicyType.ToString(), x.Premium,
                StartDate = DateOnly.FromDateTime(x.StartDate), ExpiryDate = DateOnly.FromDateTime(x.ExpiryDate),
                x.Notes, x.Files, x.Tags, Expiry = CheckExpiry(x.StartDate, x.ExpiryDate, today)
            }));
    }

    [HttpGet("/api/vehicle/pucrecords")]
    [TypeFilter(typeof(APIKeyFilter))]
    public IActionResult PucRecords(int vehicleId)
    {
        var error = CheckComplianceAccess(vehicleId, HouseholdPermission.View);
        if (error != null) return error;
        var today = DateOnly.FromDateTime(DateTime.Today);
        return Json(_pucRecordDataAccess.GetPUCRecordsByVehicleId(vehicleId)
            .OrderByDescending(x => x.ExpiryDate).ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id, x.VehicleId, x.CertificateNumber, x.TestCenter,
                TestDate = DateOnly.FromDateTime(x.TestDate), ExpiryDate = DateOnly.FromDateTime(x.ExpiryDate),
                x.Notes, x.Files, x.Tags, Expiry = CheckExpiry(x.TestDate, x.ExpiryDate, today)
            }));
    }

    [HttpPost("/api/vehicle/insurancerecords")]
    [HttpPut("/api/vehicle/insurancerecords/{id:int:min(1)}")]
    [TypeFilter(typeof(APIKeyFilter), Arguments = new object[] { HouseholdPermission.Edit })]
    public IActionResult WriteInsuranceRecord(int vehicleId, [FromRoute] int? id, [FromBody] InsuranceRecordChange? input)
    {
        var error = CheckComplianceAccess(vehicleId, HouseholdPermission.Edit);
        if (error != null) return error;
        if (!ModelState.IsValid || input == null)
            return BadRequest(OperationResponse.Failed("Provide a valid JSON record with dates in YYYY-MM-DD format."));

        using var transaction = new WorkshopTransaction(_configuration, _liteDB, "insurancerecords");
        var record = id.HasValue ? transaction.Get<InsuranceRecord>("insurancerecords", id.Value) : new InsuranceRecord { VehicleId = vehicleId };
        if (record == null || record.VehicleId != vehicleId)
            return NotFound(OperationResponse.Failed("Insurance record not found for this vehicle."));

        if (input.StartDate.HasValue) record.StartDate = input.StartDate.Value.ToDateTime(TimeOnly.MinValue);
        if (input.ExpiryDate.HasValue) record.ExpiryDate = input.ExpiryDate.Value.ToDateTime(TimeOnly.MinValue);
        if (!ValidComplianceDates(record.StartDate, record.ExpiryDate))
            return BadRequest(OperationResponse.Failed("Start and expiry dates are required, and expiry must be on or after the start date."));
        if (input.PolicyType != null)
        {
            var policyType = Enum.GetNames<InsurancePolicyType>().FirstOrDefault(x => x.Equals(input.PolicyType, StringComparison.OrdinalIgnoreCase));
            if (policyType == null)
                return BadRequest(OperationResponse.Failed("Policy type must be Comprehensive, ThirdParty or OwnDamage."));
            record.PolicyType = Enum.Parse<InsurancePolicyType>(policyType);
        }
        if (input.Premium < 0) return BadRequest(OperationResponse.Failed("Premium cannot be negative."));
        record.Premium = input.Premium ?? record.Premium;
        record.PolicyNumber = input.PolicyNumber ?? record.PolicyNumber;
        record.InsurerName = input.InsurerName ?? record.InsurerName;
        record.Notes = input.Notes ?? record.Notes;
        record.Tags = input.Tags ?? record.Tags;
        return SaveComplianceRecord(transaction, "insurancerecords", record, id, vehicleId, record.ExpiryDate);
    }

    [HttpPost("/api/vehicle/pucrecords")]
    [HttpPut("/api/vehicle/pucrecords/{id:int:min(1)}")]
    [TypeFilter(typeof(APIKeyFilter), Arguments = new object[] { HouseholdPermission.Edit })]
    public IActionResult WritePucRecord(int vehicleId, [FromRoute] int? id, [FromBody] PucRecordChange? input)
    {
        var error = CheckComplianceAccess(vehicleId, HouseholdPermission.Edit);
        if (error != null) return error;
        if (!ModelState.IsValid || input == null)
            return BadRequest(OperationResponse.Failed("Provide a valid JSON record with dates in YYYY-MM-DD format."));
        if (input.ValidityMonths is int months && (months is not (3 or 6 or 12 or 36) || input.ExpiryDate.HasValue))
            return BadRequest(OperationResponse.Failed("Provide either an expiry date or a validity period of 3, 6, 12 or 36 months."));

        using var transaction = new WorkshopTransaction(_configuration, _liteDB, "pucrecords");
        var record = id.HasValue ? transaction.Get<PUCRecord>("pucrecords", id.Value) : new PUCRecord { VehicleId = vehicleId };
        if (record == null || record.VehicleId != vehicleId)
            return NotFound(OperationResponse.Failed("PUC record not found for this vehicle."));

        if (input.TestDate.HasValue) record.TestDate = input.TestDate.Value.ToDateTime(TimeOnly.MinValue);
        if (input.ExpiryDate.HasValue) record.ExpiryDate = input.ExpiryDate.Value.ToDateTime(TimeOnly.MinValue);
        if (input.ValidityMonths.HasValue && record.TestDate != default)
        {
            try { record.ExpiryDate = record.TestDate.Date.AddMonths(input.ValidityMonths.Value); }
            catch (ArgumentOutOfRangeException) { return BadRequest(OperationResponse.Failed("Calculated expiry date is out of range.")); }
        }
        if (!ValidComplianceDates(record.TestDate, record.ExpiryDate))
            return BadRequest(OperationResponse.Failed("Test and expiry dates are required, and expiry must be on or after the test date."));
        record.CertificateNumber = input.CertificateNumber ?? record.CertificateNumber;
        record.TestCenter = input.TestCenter ?? record.TestCenter;
        record.Notes = input.Notes ?? record.Notes;
        record.Tags = input.Tags ?? record.Tags;
        return SaveComplianceRecord(transaction, "pucrecords", record, id, vehicleId, record.ExpiryDate);
    }

    private IActionResult? CheckComplianceAccess(int vehicleId, HouseholdPermission permission)
    {
        if (vehicleId <= 0)
            return BadRequest(OperationResponse.Failed("Provide a valid vehicle id."));
        if (!_userLogic.UserCanEditVehicle(GetUserID(), vehicleId, permission))
            return StatusCode(403, OperationResponse.Failed("Access denied."));
        if (_dataAccess.GetVehicleById(vehicleId)?.Id != vehicleId)
            return NotFound(OperationResponse.Failed("Vehicle not found."));
        return null;
    }

    private IActionResult SaveComplianceRecord<T>(WorkshopTransaction transaction, string table, T record, int? id, int vehicleId, DateTime expiryDate) where T : class
    {
        var dryRun = IsDryRun;
        if (!dryRun)
        {
            id = transaction.Save(table, record, id ?? 0, vehicleId);
            transaction.Commit();
        }
        return Json(OperationResponse.Succeed(dryRun ? "Validated; no writes" : "Record saved",
            new { recordId = id, dryRun, expiryDate = DateOnly.FromDateTime(expiryDate) }));
    }

    private static bool ValidComplianceDates(DateTime start, DateTime expiry) =>
        start.Date != default && expiry.Date >= start.Date;

    private static object CheckExpiry(DateTime start, DateTime expiry, DateOnly today)
    {
        if (!ValidComplianceDates(start, expiry))
            return new { asOf = today, status = "unknown", daysUntilExpiry = (int?)null };
        var daysUntilExpiry = DateOnly.FromDateTime(expiry).DayNumber - today.DayNumber;
        var status = DateOnly.FromDateTime(start) > today ? "upcoming" : daysUntilExpiry switch
        {
            < 0 => "expired",
            0 => "expires_today",
            <= 30 => "expiring_soon",
            _ => "valid"
        };
        return new { asOf = today, status, daysUntilExpiry };
    }
}

public sealed record InsuranceRecordChange(DateOnly? StartDate, DateOnly? ExpiryDate, string? PolicyNumber,
    string? InsurerName, string? PolicyType, decimal? Premium, string? Notes, List<string>? Tags);

public sealed record PucRecordChange(DateOnly? TestDate, DateOnly? ExpiryDate, int? ValidityMonths,
    string? CertificateNumber, string? TestCenter, string? Notes, List<string>? Tags);
