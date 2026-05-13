-- DFHack's gui/mod-manager exports have changed between releases. This script probes the old
-- and current function names, then returns explicit diagnostics instead of malformed mod data.
local function append_line(lines, value)
    table.insert(lines, tostring(value))
end

local function get_exported_keys(module)
    local keys = {}
    if type(module) ~= 'table' then
        return keys
    end

    for key, _ in pairs(module) do
        table.insert(keys, tostring(key))
    end

    table.sort(keys)
    return keys
end

local function append_exported_keys(lines, manager)
    append_line(lines, 'Exported keys from reqscript("gui/mod-manager"):')

    local keys = get_exported_keys(manager)
    if #keys == 0 then
        append_line(lines, '(none)')
        return
    end

    for _, key in ipairs(keys) do
        append_line(lines, ' - ' .. key)
    end
end

local function describe_current_viewscreen()
    local lines = {}

    if not dfhack or not dfhack.gui or type(dfhack.gui.getCurViewscreen) ~= 'function' then
        append_line(lines, 'dfhack.gui.getCurViewscreen is unavailable')
        return table.concat(lines, '\n')
    end

    local ok, viewscreen = pcall(dfhack.gui.getCurViewscreen)
    if not ok then
        append_line(lines, 'dfhack.gui.getCurViewscreen failed: ' .. tostring(viewscreen))
        return table.concat(lines, '\n')
    end

    append_line(lines, 'Current viewscreen: ' .. tostring(viewscreen))
    if viewscreen then
        local ok_type, type_name = pcall(function() return tostring(viewscreen._type) end)
        if ok_type then
            append_line(lines, 'Current viewscreen type/name: ' .. tostring(type_name))
        end

        if type(dfhack.gui.getFocusString) == 'function' then
            local ok_focus, focus = pcall(dfhack.gui.getFocusString, viewscreen)
            if ok_focus then
                append_line(lines, 'Current viewscreen focus: ' .. tostring(focus))
            end
        end
    end

    return table.concat(lines, '\n')
end

local function build_error(manager, message)
    local lines = { 'ERROR: ' .. tostring(message) }
    append_line(lines, describe_current_viewscreen())
    append_exported_keys(lines, manager)
    return table.concat(lines, '\n')
end

local function resolve_mod_manager_api(manager)
    local api = {}
    local manager_table = type(manager) == 'table' and manager or {}

    if type(manager_table.get_newregion_viewscreen) == 'function' then
        api.get_viewscreen = manager_table.get_newregion_viewscreen
        api.get_viewscreen_name = 'manager.get_newregion_viewscreen'
    elseif type(manager_table.get_moddable_viewscreen) == 'function' then
        api.get_viewscreen = function() return manager_table.get_moddable_viewscreen('region') end
        api.get_viewscreen_name = 'manager.get_moddable_viewscreen("region")'
    elseif type(manager_table.get_any_moddable_viewscreen) == 'function' then
        api.get_viewscreen = manager_table.get_any_moddable_viewscreen
        api.get_viewscreen_name = 'manager.get_any_moddable_viewscreen'
    elseif type(get_newregion_viewscreen) == 'function' then
        api.get_viewscreen = get_newregion_viewscreen
        api.get_viewscreen_name = 'get_newregion_viewscreen'
    elseif type(get_moddable_viewscreen) == 'function' then
        api.get_viewscreen = function() return get_moddable_viewscreen('region') end
        api.get_viewscreen_name = 'get_moddable_viewscreen("region")'
    elseif type(get_any_moddable_viewscreen) == 'function' then
        api.get_viewscreen = get_any_moddable_viewscreen
        api.get_viewscreen_name = 'get_any_moddable_viewscreen'
    end

    if type(manager_table.get_modlist_fields) == 'function' then
        api.get_modlist_fields = manager_table.get_modlist_fields
        api.get_modlist_fields_name = 'manager.get_modlist_fields'
    elseif type(get_modlist_fields) == 'function' then
        api.get_modlist_fields = get_modlist_fields
        api.get_modlist_fields_name = 'get_modlist_fields'
    end

    return api
end

local function json_escape(value)
    local text = tostring(value or '')
    local replacements = {
        ['\\'] = '\\\\',
        ['"'] = '\\"',
        ['\n'] = '\\n',
        ['\r'] = '\\r',
        ['\t'] = '\\t',
        ['\b'] = '\\b',
        ['\f'] = '\\f',
    }

    return (text:gsub('[%z\1-\31\\"]', function(char)
        return replacements[char] or string.format('\\u%04x', string.byte(char))
    end))
end

local function safe_value(value)
    if value == nil then
        return ''
    end

    if type(value) == 'table' or type(value) == 'userdata' then
        local ok, table_value = pcall(function() return value.value end)
        if ok and table_value ~= nil then
            return tostring(table_value)
        end
    end

    return tostring(value)
end

local function safe_field(fields, field_name, index)
    if type(fields) ~= 'table' then
        return ''
    end

    local field = fields[field_name]
    if type(field) ~= 'table' and type(field) ~= 'userdata' then
        return ''
    end

    local ok, value = pcall(function() return field[index] end)
    if not ok then
        return ''
    end

    return safe_value(value)
end

local function safe_header(fields, index)
    if type(fields) ~= 'table' then
        return {}
    end

    local headers = fields.mod_header
    if type(headers) ~= 'table' and type(headers) ~= 'userdata' then
        return {}
    end

    local ok, header = pcall(function() return headers[index] end)
    if not ok or (type(header) ~= 'table' and type(header) ~= 'userdata') then
        return {}
    end

    return header
end

local function safe_member(value, member_name)
    if type(value) ~= 'table' and type(value) ~= 'userdata' then
        return nil
    end

    local ok, member = pcall(function() return value[member_name] end)
    if ok then
        return member
    end

    return nil
end

local function safe_header_field(mod_header, field_name)
    return safe_value(safe_member(mod_header, field_name))
end

local function collect_vector_values(vector)
    local values = {}
    if type(vector) ~= 'table' and type(vector) ~= 'userdata' then
        return values
    end

    for _, value in ipairs(vector) do
        local text = safe_value(value)
        if text ~= '' then
            table.insert(values, text)
        end
    end

    return values
end

local function collect_header_vector(mod_header, field_name)
    return collect_vector_values(safe_member(mod_header, field_name))
end

local function get_enum_constant(enum_table, names)
    if type(enum_table) ~= 'table' and type(enum_table) ~= 'userdata' then
        return nil
    end

    for _, name in ipairs(names) do
        local ok, value = pcall(function() return enum_table[name] end)
        if ok and value ~= nil then
            return tonumber(value)
        end
    end

    return nil
end

local function classify_dependency_type(raw_type)
    local text = safe_value(raw_type)
    local lower_text = string.lower(text)

    if string.find(lower_text, 'before') ~= nil then
        return 'requires_before_me'
    end
    if string.find(lower_text, 'after') ~= nil then
        return 'requires_after_me'
    end

    local numeric_type = tonumber(text)
    local enum_table = df and df.mod_header_dependency_type or nil
    local before_value = get_enum_constant(enum_table, {
        'REQUIRES_ID_BEFORE_ME',
        'RequiresIdBeforeMe',
        'requires_id_before_me',
    })
    local after_value = get_enum_constant(enum_table, {
        'REQUIRES_ID_AFTER_ME',
        'RequiresIdAfterMe',
        'requires_id_after_me',
    })

    if numeric_type ~= nil and before_value ~= nil and numeric_type == before_value then
        return 'requires_before_me'
    end
    if numeric_type ~= nil and after_value ~= nil and numeric_type == after_value then
        return 'requires_after_me'
    end

    return text
end

local function collect_dependency_metadata(mod_header)
    local dependencies = collect_header_vector(mod_header, 'dependencies')
    local dependency_types = collect_header_vector(mod_header, 'dependency_type')
    local must_be_after = {}
    local must_be_before = {}
    local raw_dependencies = {}

    for i, dependency in ipairs(dependencies) do
        local raw_type = dependency_types[i] or ''
        local kind = classify_dependency_type(raw_type)
        table.insert(raw_dependencies, kind .. ':' .. dependency)

        -- DF token semantics: REQUIRES_ID_BEFORE_ME means that dependency must load before this mod.
        -- Some current DFHack builds expose dependency_type as opaque userdata, so keep the
        -- raw value for diagnostics and default unclassified dependencies to "Must be after".
        if kind == 'requires_before_me' then
            table.insert(must_be_after, dependency)
        elseif kind == 'requires_after_me' then
            table.insert(must_be_before, dependency)
        elseif dependency ~= '' then
            table.insert(must_be_after, dependency)
        end
    end

    return must_be_after, must_be_before, raw_dependencies, dependency_types
end

local function format_numeric_version(value)
    local text = tostring(value or '')
    if text == '' then
        return ''
    end

    if string.find(text, '%.') ~= nil or #text <= 2 then
        return text
    end

    return string.sub(text, 1, #text - 2) .. '.' .. string.sub(text, #text - 1)
end

local function add_json_field(parts, key, value)
    local text = safe_value(value)
    if text ~= '' then
        table.insert(parts, '"' .. json_escape(key) .. '": "' .. json_escape(text) .. '"')
    end
end

local function add_json_list(parts, key, values)
    if #values > 0 then
        add_json_field(parts, key, table.concat(values, '\n'))
    end
end

local function build_header_json(fields, index, mod_header)
    local parts = {}

    local name = safe_field(fields, 'name', index)
    local displayed_version = safe_field(fields, 'displayed_version', index)
    local id = safe_field(fields, 'id', index)
    local earliest_compat_numeric_version = safe_field(fields, 'earliest_compat_numeric_version', index)
    local numeric_version = safe_field(fields, 'numeric_version', index)
    local src_dir = safe_field(fields, 'src_dir', index)

    add_json_field(parts, 'name', name)
    add_json_field(parts, 'displayed_name', name)
    add_json_field(parts, 'id', id)
    add_json_field(parts, 'numeric_version', numeric_version)
    add_json_field(parts, 'displayed_version', displayed_version)
    add_json_field(parts, 'earliest_compat_numeric_version', earliest_compat_numeric_version)
    add_json_field(parts, 'earliest_compatible_numeric_version', earliest_compat_numeric_version)
    add_json_field(parts, 'earliest_compatible_displayed_version', format_numeric_version(earliest_compat_numeric_version))
    add_json_field(parts, 'src_dir', src_dir)
    add_json_field(parts, 'source_dir', src_dir)

    for _, field_name in ipairs({
        'author',
        'description',
        'steam_file_id',
        'steam_title',
        'steam_description',
    }) do
        add_json_field(parts, field_name, safe_header_field(mod_header, field_name))
    end

    local header_name = safe_header_field(mod_header, 'name')
    if header_name ~= '' then
        add_json_field(parts, 'header_name', header_name)
    end

    local must_be_after, must_be_before, raw_dependencies, dependency_types = collect_dependency_metadata(mod_header)
    add_json_list(parts, 'must_be_after', must_be_after)
    add_json_list(parts, 'requires_id_before_me', must_be_after)
    add_json_list(parts, 'must_be_before', must_be_before)
    add_json_list(parts, 'requires_id_after_me', must_be_before)
    add_json_list(parts, 'dependencies', raw_dependencies)
    add_json_list(parts, 'dependency_type', dependency_types)
    add_json_list(parts, 'conflicts', collect_header_vector(mod_header, 'conflicts'))
    add_json_list(parts, 'steam_tags', collect_header_vector(mod_header, 'steam_tag'))
    add_json_list(parts, 'steam_key_tags', collect_header_vector(mod_header, 'steam_key_tag'))
    add_json_list(parts, 'steam_value_tags', collect_header_vector(mod_header, 'steam_value_tag'))

    return '{' .. table.concat(parts, ',') .. '}'
end

function GetAllMods()
    local manager_ok, manager = pcall(reqscript, 'gui/mod-manager')
    if not manager_ok then
        return build_error(nil, 'reqscript("gui/mod-manager") failed: ' .. tostring(manager))
    end

    local api = resolve_mod_manager_api(manager)
    local missing = {}

    if not api.get_viewscreen then
        table.insert(missing, 'get_newregion_viewscreen/get_moddable_viewscreen/get_any_moddable_viewscreen')
    end
    if not api.get_modlist_fields then
        table.insert(missing, 'get_modlist_fields')
    end
    if #missing > 0 then
        return build_error(manager, 'DFHack gui/mod-manager compatibility failure. Missing required function(s): ' .. table.concat(missing, ', '))
    end

    local vs_ok, viewScreen = pcall(api.get_viewscreen)
    if not vs_ok then
        return build_error(manager, api.get_viewscreen_name .. ' failed: ' .. tostring(viewScreen))
    end
    if viewScreen == nil then
        return build_error(manager, api.get_viewscreen_name .. ' returned nil. Navigate to the Dwarf Fortress world creation mod selection screen and try again.')
    end

    local fields_ok, allAvailableMods = pcall(api.get_modlist_fields, 'base_available', viewScreen)
    if not fields_ok then
        return build_error(manager, api.get_modlist_fields_name .. '("base_available", viewscreen) failed: ' .. tostring(allAvailableMods))
    end
    if type(allAvailableMods) ~= 'table' then
        return build_error(manager, api.get_modlist_fields_name .. '("base_available", viewscreen) returned ' .. type(allAvailableMods) .. ', expected table.')
    end
    if type(allAvailableMods.id) ~= 'table' and type(allAvailableMods.id) ~= 'userdata' then
        return build_error(manager, 'base_available mod fields did not include an id array.')
    end

    local output = {}
    for i, id_entry in ipairs(allAvailableMods.id) do
        local name = safe_field(allAvailableMods, 'name', i)
        local displayed_version = safe_field(allAvailableMods, 'displayed_version', i)
        local id = safe_value(id_entry)
        local earliest_compat_numeric_version = safe_field(allAvailableMods, 'earliest_compat_numeric_version', i)
        local numeric_version = safe_field(allAvailableMods, 'numeric_version', i)
        local src_dir = safe_field(allAvailableMods, 'src_dir', i)
        local mod_header = safe_header(allAvailableMods, i)
        local mod_header_json = build_header_json(allAvailableMods, i, mod_header)

        table.insert(output, name .. '|' .. displayed_version .. '|' .. id .. '|' .. earliest_compat_numeric_version .. '|' .. numeric_version .. '|' .. src_dir .. '===' .. mod_header_json)
    end

    return table.concat(output, '___')
end

print(GetAllMods())
