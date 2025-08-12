#!/bin/bash

# Script to refactor WolverineMarten namespace to Critter
# This script will update all namespaces, imports, project references, etc.

set -e  # Exit on error

echo "=== Namespace Refactoring Script ==="
echo "Changing 'WolverineMarten' to 'Critter' throughout the codebase"
echo ""

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
NC='\033[0m' # No Color

# Function to update file content
update_file_content() {
    local file="$1"
    if [[ -f "$file" ]]; then
        # Check if file contains the old namespace
        if grep -q "WolverineMarten" "$file"; then
            echo "  Updating: $file"
            # Use sed to replace all occurrences
            if [[ "$OSTYPE" == "darwin"* ]]; then
                # macOS sed syntax
                sed -i '' 's/WolverineMarten/Critter/g' "$file"
            else
                # Linux sed syntax
                sed -i 's/WolverineMarten/Critter/g' "$file"
            fi
        fi
    fi
}

# Function to rename files
rename_files() {
    echo -e "${YELLOW}Renaming project and solution files...${NC}"
    
    # Find and rename all files with WolverineMarten in the name
    find . -type f -name "*WolverineMarten*" | while read -r file; do
        newname=$(echo "$file" | sed 's/WolverineMarten/Critter/g')
        echo "  Renaming: $file -> $newname"
        mv "$file" "$newname"
    done
    echo ""
}

# Function to rename directories
rename_directories() {
    echo -e "${YELLOW}Renaming directories...${NC}"
    
    # Find and rename directories (deepest first to avoid path issues)
    find . -type d -name "*WolverineMarten*" | sort -r | while read -r dir; do
        newname=$(echo "$dir" | sed 's/WolverineMarten/Critter/g')
        if [[ "$dir" != "$newname" ]]; then
            echo "  Renaming: $dir -> $newname"
            mv "$dir" "$newname"
        fi
    done
    echo ""
}

# Main refactoring process
main() {
    echo "Starting refactoring process..."
    echo ""
    
    # Update C# files
    echo -e "${YELLOW}Updating C# source files...${NC}"
    find . -type f \( -name "*.cs" -o -name "*.csproj" \) | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Update solution files
    echo -e "${YELLOW}Updating solution files...${NC}"
    find . -type f -name "*.sln" | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Update JSON files
    echo -e "${YELLOW}Updating JSON configuration files...${NC}"
    find . -type f -name "*.json" | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Update markdown files
    echo -e "${YELLOW}Updating documentation files...${NC}"
    find . -type f -name "*.md" | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Update XML files (like .props, .targets)
    echo -e "${YELLOW}Updating XML build files...${NC}"
    find . -type f \( -name "*.props" -o -name "*.targets" -o -name "*.xml" \) | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Update YAML files (GitHub Actions, etc.)
    echo -e "${YELLOW}Updating YAML files...${NC}"
    find . -type f \( -name "*.yml" -o -name "*.yaml" \) | while read -r file; do
        update_file_content "$file"
    done
    echo ""
    
    # Rename files containing WolverineMarten
    rename_files
    
    # Rename directories containing WolverineMarten
    rename_directories
    
    echo -e "${GREEN}=== Refactoring Complete ===${NC}"
    echo ""
    echo "Next steps:"
    echo "1. Review the changes using: git diff"
    echo "2. Build the solution: dotnet build"
    echo "3. Run tests: dotnet test"
    echo "4. If everything looks good, commit the changes"
    echo ""
    echo "If you need to revert, use: git reset --hard"
}

# Confirmation prompt
echo "This script will:"
echo "  - Replace all occurrences of 'WolverineMarten' with 'Critter'"
echo "  - Rename files and directories containing 'WolverineMarten'"
echo "  - Update namespaces, project references, and documentation"
echo ""
echo "NOTE: You can revert changes using 'git reset --hard' if needed"
echo ""
read -p "Do you want to proceed? (y/n): " -n 1 -r
echo ""

if [[ $REPLY =~ ^[Yy]$ ]]; then
    main
else
    echo "Refactoring cancelled."
    exit 0
fi