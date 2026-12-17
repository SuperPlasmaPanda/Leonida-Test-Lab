#pragma once

#include <vise/offline_core.hpp>

#include "offline_plugin.hpp"

#include <algorithm>
#include <cstddef>
#include <filesystem>
#include <memory>
#include <string>
#include <system_error>
#include <utility>
#include <vector>

namespace vise::offline {

namespace detail {

inline bool has_asi_extension(const std::filesystem::path& path)
{
    const auto ext = path.extension().u8string();
    if (ext.size() != 4)
        return false;

    const auto to_ascii_lower = [](char8_t ch) noexcept -> char8_t {
        if (ch >= u8'A' && ch <= u8'Z')
            return static_cast<char8_t>(ch - u8'A' + u8'a');
        return ch;
    };

    return ext[0] == u8'.' &&
           to_ascii_lower(ext[1]) == u8'a' &&
           to_ascii_lower(ext[2]) == u8's' &&
           to_ascii_lower(ext[3]) == u8'i';
}

inline PluginLoadDiagnostic make_not_regular_file_error(const std::filesystem::path& path,
                                                        const std::error_code& ec)
{
    PluginLoadDiagnostic result{};
    result.error = PluginLoadError::module_load_failed;
    result.status = VISE_ERR_UNAVAILABLE;
    result.plugin_name = plugin_display_name(path);
    if (ec) {
        result.message = "failed to load plugin module '" + result.plugin_name +
                         "': " + ec.message();
    } else {
        result.message = "failed to load plugin module '" + result.plugin_name +
                         "': path is not a regular file";
    }
    return result;
}

} // namespace detail

class PluginManager {
public:
    struct DirectoryLoadReport {
        std::size_t loaded = 0;
        std::vector<PluginLoadDiagnostic> failures;
    };

    explicit PluginManager(Core& core) noexcept
        : core_(core)
    {
    }

    ~PluginManager()
    {
        unload_all();
    }

    PluginManager(const PluginManager&) = delete;
    PluginManager& operator=(const PluginManager&) = delete;
    PluginManager(PluginManager&&) = delete;
    PluginManager& operator=(PluginManager&&) = delete;

    PluginLoadDiagnostic load_plugin(const std::filesystem::path& path)
    {
        std::error_code ec;
        const auto status = std::filesystem::status(path, ec);
        if (ec || !std::filesystem::is_regular_file(status))
            return detail::make_not_regular_file_error(path, ec);

        auto module = std::make_unique<OfflineModule>(path);
        auto session = std::make_unique<Core::Plugin>(core_);

        auto diagnostic = start_offline_plugin(*module, *session);
        if (diagnostic.error != PluginLoadError::none || diagnostic.status != VISE_OK) {
            session->stop();
            session.reset();
            module.reset();
            return diagnostic;
        }

        LoadedPlugin loaded{};
        loaded.path = path;
        loaded.display_name = diagnostic.plugin_name.empty()
                                  ? plugin_display_name(path)
                                  : diagnostic.plugin_name;
        loaded.module = std::move(module);
        loaded.session = std::move(session);
        plugins_.push_back(std::move(loaded));
        return diagnostic;
    }

    // larp frontier: a plugin linked into the host's executable (no module), started like a loaded one.
    PluginLoadDiagnostic load_builtin(const char* name, vise_plugin_entry_fn init,
                                      vise_plugin_shutdown_fn shutdown)
    {
        auto session = std::make_unique<Core::Plugin>(core_);
        PluginLoadDiagnostic diagnostic{};
        diagnostic.plugin_name = name ? name : "built-in";
        if (!init || session->start(init, shutdown) != VISE_OK) {
            diagnostic.error = PluginLoadError::init_failed;
            diagnostic.status = init ? session->start_diagnostic().status : VISE_ERR_NOT_FOUND;
            diagnostic.message = "built-in plugin '" + diagnostic.plugin_name + "' did not start";
            session->stop();
            return diagnostic;
        }
        diagnostic.start = session->start_diagnostic();
        LoadedPlugin loaded{};
        loaded.path = std::filesystem::path(diagnostic.plugin_name);
        loaded.display_name = diagnostic.plugin_name;
        loaded.session = std::move(session);
        plugins_.push_back(std::move(loaded));
        return diagnostic;
    }

    DirectoryLoadReport load_directory(const std::filesystem::path& directory)
    {
        DirectoryLoadReport report{};

        std::error_code ec;
        std::filesystem::directory_iterator it(directory, ec);
        if (ec)
            return report;

        struct Candidate {
            std::u8string sort_key;
            std::filesystem::path path;
        };

        std::vector<Candidate> candidates;
        const std::filesystem::directory_iterator end;
        while (it != end) {
            const auto& entry = *it;
            std::error_code entry_ec;
            const bool regular = entry.is_regular_file(entry_ec);
            if (!entry_ec && regular && detail::has_asi_extension(entry.path())) {
                candidates.push_back(Candidate{
                    entry.path().filename().u8string(),
                    entry.path(),
                });
            }
            it.increment(ec);
            if (ec)
                break;
        }

        std::sort(candidates.begin(), candidates.end(),
                  [](const Candidate& lhs, const Candidate& rhs) {
                      if (lhs.sort_key != rhs.sort_key)
                          return lhs.sort_key < rhs.sort_key;
                      return lhs.path.u8string() < rhs.path.u8string();
                  });

        for (const auto& candidate : candidates) {
            auto diagnostic = load_plugin(candidate.path);
            if (diagnostic.error == PluginLoadError::none && diagnostic.status == VISE_OK) {
                ++report.loaded;
            } else {
                report.failures.push_back(std::move(diagnostic));
            }
        }

        return report;
    }

    void unload_all() noexcept
    {
        for (auto it = plugins_.rbegin(); it != plugins_.rend(); ++it) {
            if (it->session) {
                it->session->stop();
                it->session.reset();
            }
        }
        for (auto it = plugins_.rbegin(); it != plugins_.rend(); ++it) {
            it->module.reset();
        }
        plugins_.clear();
    }

    std::size_t loaded_count() const noexcept
    {
        return plugins_.size();
    }

    std::vector<std::string> loaded_names() const
    {
        std::vector<std::string> names;
        names.reserve(plugins_.size());
        for (const auto& plugin : plugins_)
            names.push_back(plugin.display_name);
        return names;
    }

    template <typename Function>
    Function find_loaded_symbol(const char* name) const noexcept
    {
        if (!name || name[0] == '\0')
            return nullptr;
        for (const auto& entry : plugins_) {
            if (!entry.module)
                continue;
            if (auto sym = entry.module->symbol<Function>(name))
                return sym;
        }
        return nullptr;
    }

private:
    struct LoadedPlugin {
        std::filesystem::path path;
        std::string display_name;
        std::unique_ptr<OfflineModule> module;
        std::unique_ptr<Core::Plugin> session;
    };

    Core& core_;
    std::vector<LoadedPlugin> plugins_;
};

using DirectoryLoadReport = PluginManager::DirectoryLoadReport;

} // namespace vise::offline
