using CMS.DataEngine;
using CMS.FormEngine;
using CMS.Modules;

namespace Kentico.Xperience.Lucene.Core;

/// <summary>
/// Provides functionality to install and configure the Lucene module for Kentico Xperience.
/// </summary>
/// <param name="resourceProvider">The <see cref="IInfoProvider{ResourceInfo}"/> used to retrieve <see cref="ResourceInfo"/>.</param>
public class LuceneModuleInstaller(IInfoProvider<ResourceInfo> resourceProvider)
{
    // Namespace of the generated Info classes; keep it, the classes are public API
    private const string CODE_GENERATION_NAMESPACE = "Kentico.Xperience.Lucene.Core";

    private readonly IInfoProvider<ResourceInfo> resourceProvider = resourceProvider;


    /// <summary>
    /// Installs the necessary resources and configurations for the Lucene integration.
    /// </summary>
    public void Install()
    {
        var resource = resourceProvider.Get("CMS.Integration.Lucene")
            // Handle v4.0.0 resource name manually until migrations are enabled
            ?? resourceProvider.Get("Kentico.Xperience.Lucene")
            ?? new ResourceInfo();

        InitializeResource(resource);
        InstallLuceneItemInfo(resource);
        InstallLuceneLanguageInfo(resource);
        InstallLuceneIndexPathItemInfo(resource);
        InstallLuceneContentTypeItemInfo(resource);
        InstallLuceneReusableContentTypeItemInfo(resource);
        InstallLuceneIndexAssemblyVersionItemInfo(resource);
    }


    /// <summary>
    /// Initializes the specified resource with predefined values for integration with Kentico and Lucene.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> object to initialize. </param>
    /// <returns>The updated <see cref="ResourceInfo"/> object with initialized values for display name, resource name,
    /// description, and development status.</returns>
    public ResourceInfo InitializeResource(ResourceInfo resource)
    {
        resource.ResourceDisplayName = "Kentico Integration - Lucene";

        // Prefix ResourceName with "CMS" to prevent C# class generation
        // Classes are already available through the library itself
        resource.ResourceName = "CMS.Integration.Lucene";
        resource.ResourceDescription = "Kentico Lucene custom data";
        resource.ResourceIsInDevelopment = false;
        if (resource.HasChanged)
        {
            resourceProvider.Set(resource);
        }

        return resource;
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneIndexItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneItemInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneIndexItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneIndexItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneIndexItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneIndexItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Index Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneIndexItemInfo.OBJECT_TYPE, nameof(LuceneIndexItemInfo.LuceneIndexItemGuid), codeNameColumn: nameof(LuceneIndexItemInfo.LuceneIndexItemIndexName), displayNameColumn: nameof(LuceneIndexItemInfo.LuceneIndexItemIndexName));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneIndexItemInfo.LuceneIndexItemId));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemGuid),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
            Enabled = true,
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemIndexName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemDisplayName),
            AllowEmpty = true,
            Visible = true,
            Precision = 0,
            Size = 200,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemStrategyName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemAnalyzerName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemUseLanguageFallbacks),
            AllowEmpty = true,
            Visible = true,
            DataType = "boolean",
            DefaultValue = "true",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexItemInfo.LuceneIndexItemRebuildHook),
            AllowEmpty = true,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneIncludedPathItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneIndexPathItemInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneIncludedPathItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneIncludedPathItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneIncludedPathItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneIncludedPathItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Path Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneIncludedPathItemInfo.OBJECT_TYPE, nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemGuid), displayNameColumn: nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemChannelName));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemId));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemGuid),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
            Enabled = true,
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemAliasPath),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true,
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemChannelName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIndexItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required
        };

        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneIndexAssemblyVersionItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneIndexAssemblyVersionItemInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneIndexAssemblyVersionItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneIndexAssemblyVersionItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneIndexAssemblyVersionItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneIndexAssemblyVersionItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Index Assembly Version Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneIndexAssemblyVersionItemInfo.OBJECT_TYPE, nameof(LuceneIndexAssemblyVersionItemInfo.LuceneIndexAssemblyVersionItemGuid));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneIndexAssemblyVersionItemInfo.LuceneIndexAssemblyVersionItemID));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexAssemblyVersionItemInfo.LuceneIndexAssemblyVersionItemGuid),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
            Enabled = true,
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexAssemblyVersionItemInfo.LuceneIndexAssemblyVersionItemAssemblyVersion),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexAssemblyVersionItemInfo.LuceneIndexAssemblyVersionItemIndexItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIndexItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required
        };
        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneIndexLanguageItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneLanguageInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneIndexLanguageItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneIndexLanguageItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneIndexLanguageItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneIndexLanguageItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Indexed Language Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneIndexLanguageItemInfo.OBJECT_TYPE, nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemGuid), displayNameColumn: nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemName));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemID));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true,
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemGuid),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
            Enabled = true
        };

        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIndexItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required,
        };

        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneReusableContentTypeItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneReusableContentTypeItemInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneReusableContentTypeItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneReusableContentTypeItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneReusableContentTypeItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneReusableContentTypeItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Reusable Content Type Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneReusableContentTypeItemInfo.OBJECT_TYPE, nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemGuid), displayNameColumn: nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemContentTypeName));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemId));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemContentTypeName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true,
            IsUnique = false
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemGuid),
            Enabled = true,
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
        };

        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIndexItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required
        };

        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Configures and installs the <see cref="LuceneContentTypeItemInfo"/> for the specified resource.
    /// </summary>
    /// <param name="resource">The <see cref="ResourceInfo"/> for which the Lucene index item information is being installed.</param>
    public void InstallLuceneContentTypeItemInfo(ResourceInfo resource)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(LuceneContentTypeItemInfo.OBJECT_TYPE) ?? DataClassInfo.New(LuceneContentTypeItemInfo.OBJECT_TYPE);

        info.ClassName = LuceneContentTypeItemInfo.TYPEINFO.ObjectClassName;
        info.ClassTableName = LuceneContentTypeItemInfo.TYPEINFO.ObjectClassName.Replace(".", "_");
        info.ClassDisplayName = "Lucene Type Item";
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        SetCodeGenerationSettings(info, LuceneContentTypeItemInfo.OBJECT_TYPE, nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemGuid), displayNameColumn: nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemContentTypeName));

        var formInfo = FormHelper.GetBasicFormDefinition(nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemId));

        var formItem = new FormFieldInfo
        {
            Name = nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemContentTypeName),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            Size = 100,
            DataType = "text",
            Enabled = true,
            IsUnique = false
        };
        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIncludedPathItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIncludedPathItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required,
        };

        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemGuid),
            Enabled = true,
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "guid",
        };

        formInfo.AddFormItem(formItem);

        formItem = new FormFieldInfo
        {
            Name = nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIndexItemId),
            AllowEmpty = false,
            Visible = true,
            Precision = 0,
            DataType = "integer",
            ReferenceToObjectType = LuceneIndexItemInfo.OBJECT_TYPE,
            ReferenceType = ObjectDependencyEnum.Required
        };

        formInfo.AddFormItem(formItem);

        SetFormDefinition(info, formInfo);

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }


    /// <summary>
    /// Sets the code generator settings of a class, so classes generated from a database (for example the
    /// sample's, with ./scripts/Update-ObjectTypeClasses.ps1) match the library's: namespace, identifier
    /// columns.
    /// </summary>
    /// <param name="info">The class.</param>
    /// <param name="objectType">The object type of the class.</param>
    /// <param name="guidColumn">The GUID column.</param>
    /// <param name="codeNameColumn">The code name column, if the class has one.</param>
    /// <param name="displayNameColumn">The display name column, if the class has one.</param>
    private static void SetCodeGenerationSettings(
        DataClassInfo info,
        string objectType,
        string guidColumn,
        string codeNameColumn = "",
        string displayNameColumn = "") =>
        info.ClassCodeGenerationSettingsInfo = new ClassCodeGenerationSettings
        {
            NameSpace = CODE_GENERATION_NAMESPACE,
            ObjectType = objectType,
            GuidColumn = guidColumn,
            CodeNameColumn = codeNameColumn,
            DisplayNameColumn = displayNameColumn,
            // Hashtables stay off: the generator's [InfoCache] can't set Priority, so classes that cache
            // (LuceneIndexItemInfo) declare [InfoCache(..., Priority = NotRemovable)] in their partial class.
            // [InfoCache] allows one use per class, so enabling these would generate a second one and fail the build.
            UseIdHashtable = false,
            UseNameHashtable = false,
        };

    /// <summary>
    /// Ensure that the form is upserted with any existing form
    /// </summary>
    /// <param name="info"></param>
    /// <param name="form"></param>
    private static void SetFormDefinition(DataClassInfo info, FormInfo form)
    {
        if (info.ClassID > 0)
        {
            var existingForm = new FormInfo(info.ClassFormDefinition);
            existingForm.CombineWithForm(form, new());
            info.ClassFormDefinition = existingForm.GetXmlDefinition();
        }
        else
        {
            info.ClassFormDefinition = form.GetXmlDefinition();
        }
    }
}
