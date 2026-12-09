namespace Laters.Models;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// all jobs have a common base, detailing
/// common properties required to action a job
/// </summary>
public abstract class JobBase : Entity
{
    /// <summary>
    /// the name of the window to apply
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public virtual string WindowName { get; set; } = "global";
 
    /// <summary>
    /// the number of times we should retry a job
    /// </summary>
    public virtual int MaxRetries { get; set; } = 5;
    
    /// <summary>
    /// the time in which we need to process the job within 
    /// be careful as it will DELETE the job once this time has expired
    /// </summary>
    public virtual int? TimeToLiveInSeconds { get; set; } = 10000;
    
    /// <summary>
    /// overrides <see cref="Configuration.RetryConfiguration.InitialDelayInSeconds"/> for this job, null uses the configuration
    /// </summary>
    /// <remarks>not stored by the Entity Framework provider (it needs a migration), which always uses the configuration</remarks>
    public virtual double? RetryInitialDelayInSeconds { get; set; }

    /// <summary>
    /// overrides <see cref="Configuration.RetryConfiguration.MaxDelayInSeconds"/> for this job, null uses the configuration
    /// </summary>
    /// <remarks>not stored by the Entity Framework provider (it needs a migration), which always uses the configuration</remarks>
    public virtual double? RetryMaxDelayInSeconds { get; set; }

    /// <summary>
    /// the job payload which the <see cref="IJobHandler{T}"/> will be provided to process with.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public virtual string Payload { get; set; } = null!;

    /// <summary>
    /// the job type, this is used to let us know which job handler to process
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public virtual string JobType { get; set; } = null!;
    
    /// <summary>
    /// meta data to add to the processing of the job
    /// </summary>
    public virtual Dictionary<string, string> Headers { get; set; } = new();
}