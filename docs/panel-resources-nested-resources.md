# Nested resources

Panel supports editing children in their parent’s form and managing them in a relation table. It does not currently register nested resource routes such as `/projects/{project}/tasks/{task}`.

```csharp
Repeater.Make("Lines").Relationship().OrderColumn("Position")
    .Schema(TextInput.Make("Description").Required(),
            TextInput.Make("Quantity").Numeric().Required());
```

Here `Lines` is a mapped has-many relationship. Saving the parent assigns the foreign key and validates child changes in the same transaction. Use a [relation manager](panel-resources-managing-relationships.md) when children need their own search, table or attach/detach action.
